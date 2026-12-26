using RPG4.Backpack.Equipment;
using UnityEngine;
using UnityEngine.Pool;

// 本地模型提供候选，权威判定只读地图、枪械参数和该次显示的简化身体。整发落空绝不补算。
internal static class CombatHitValidator
{
    internal static bool PlausibleAim(Vector3 priorAim, float elapsed, in WeaponShotOrigin pose,
        in CombatShotRequest request, double age)
    {
        if (!(Mathf.Abs(request.Sight.sqrMagnitude - 1f) < 0.001f &&
            Mathf.Abs(request.Forward.sqrMagnitude - 1f) < 0.001f &&
            Mathf.Abs(request.Motion.Aim.sqrMagnitude - 1f) < 0.001f &&
            Vector3.Dot(request.Motion.Aim, request.Sight) >= 0.98f)) return false;

        // 允许摄像机快速转向。不以根据本次请求构造的逻辑枪口反过来佐证自己的朝向。
        float gap = Mathf.Clamp(Mathf.Max(elapsed, (float)age), 0f, 0.2f);
        float minFacing = Mathf.Cos((50f + gap * 500f) * Mathf.Deg2Rad);
        return Vector3.Dot(priorAim, request.Sight) >= minFacing && AllowsMuzzle(pose, request);
    }

    private static bool AllowsMuzzle(in WeaponShotOrigin pose, in CombatShotRequest request)
    {
        Vector3 barrel = request.Muzzle - request.Shoulder;
        return ShotAim.MuzzleInFront(barrel, request.Sight) &&
            ShotAim.AllowsDirection(request.Sight, request.Forward) &&
            Vector3.Distance(request.Shoulder, pose.Shoulder) <= 0.5f &&
            Vector3.Distance(request.Muzzle, pose.Muzzle.position) <= 1.1f &&
            barrel.magnitude <= Vector3.Distance(pose.Muzzle.position, pose.Shoulder) + 0.65f;
    }

    // 一发内同一目标只有一份显示快照。部位和落点可因弹丸不同而变化。
    private struct Report
    {
        internal CombatContact Sample;
        internal Player Target;
        internal CharacterHealth Health;
        internal CombatBody Body;

        internal readonly bool MatchesSample(in CombatContact contact) =>
            Sample.MotionEpoch == contact.MotionEpoch && Sample.First == contact.First &&
            Sample.Last == contact.Last && Sample.Fraction == contact.Fraction;
    }

    // 房主直接提交本机已获许可的同一发，不再创建一次库存事务或向自己发送网络消息。
    internal static BulletImpacts Validate(PlayerSync shooter, CharacterHealth health, in WeaponShotOrigin pose,
        in CombatShotRequest request, in WeaponShot shot, double age)
    {
        BulletImpacts impacts = default;
        var source = shooter.Actor;
        var session = shooter.Session;
        if (!AllowsMuzzle(pose, request)) return impacts;
        using var pool = DictionaryPool<uint, Report>.Get(out var reports);
        foreach (var hit in request.Pellets)
            if (hit.Target != 0) reports.TryAdd(hit.Target, new Report { Sample = hit });
        if (reports.Count == 0) return impacts;

        double maxAge = System.Math.Clamp(age + 0.18, MotionSync.IdleInterval, MotionSync.ShotHistoryWindow);
        // 该发所有弹丸共用一个有界的观察时刻。第三人挡弹不再取决于各目标最后一次心跳。
        if (!(request.ViewDelay >= 0f && request.ViewDelay <= (float)MotionSync.ObserverDelay)) return impacts;
        double now = Time.unscaledTimeAsDouble;
        double actionTime = source.IsLocal ? now : System.Math.Clamp(request.Order.Time, now - maxAge, now);
        double viewTime = System.Math.Max(now - maxAge, actionTime - request.ViewDelay);
        using var scene = new CombatRay(source, request.Muzzle, shot.Range);

        void Include(PlayerSync sync, in ObservationWindow window)
        {
            if (sync == null || sync == shooter || !sync.HasEntered) return;
            var actor = sync.Actor;
            if (!actor || !actor.isActiveAndEnabled || actor.gameObject.scene != source.gameObject.scene) return;
            uint id = actor.ActorId;
            bool claimed = reports.TryGetValue(id, out var report);
            if (source.IsLocal)
            {
                if (actor.IsDead) return;
                var displayed = sync.DisplayedPose;
                if (!scene.InRange(displayed.Feet)) return;
                var local = displayed.Body(actor);
                scene.Add(actor, local);
                if (!claimed) return;
                report.Body = local;
            }
            else
            {
                // 只有一个候选目标时，所有射线都会跳过它。多目标时，其他弹丸的遮挡
                // 使用整发的共同观察时间，不能通过申报另一颗弹的端点改变挡弹位置。
                if ((!claimed || reports.Count > 1) && window.Contains(actionTime) &&
                    sync.Bodies.TryAt(viewTime, window, out var blocker) && scene.InRange(blocker.Feet))
                    scene.Add(actor, blocker.Body(actor));
                if (!claimed || actor.IsDead ||
                    !sync.Bodies.TrySeen(report.Sample, maxAge, actionTime, window, out var seen) ||
                    !scene.InRange(seen.Feet)) return;
                report.Body = seen.Body(actor);
            }
            if (!actor.TryGetComponent(out CharacterHealth receiver) || !receiver.isActiveAndEnabled ||
                receiver.Faction == health.Faction) return;
            report.Target = actor;
            report.Health = receiver;
            reports[id] = report;
        }

        if (source.IsLocal)
        {
            var actors = source.BattleActors;
            for (int i = 0; actors != null && i < actors.Count; ++i)
                if (actors[i]) Include(session.Find(actors[i].ActorId), default);
        }
        else
        {
            var seat = session.Server.Member(shooter.Owner);
            if (seat == null) return impacts;
            foreach (var pair in seat.Observed) Include(session.Find(pair.Key), pair.Value.Window);
            foreach (var past in seat.Departed) Include(session.Find(past.Id), past.Window);
        }

        Physics.SyncTransforms();
        var spread = new ShotSpread(shot, request.Forward);
        float divergence = ShotAim.Divergence(request.Forward, request.Sight);
        float epsilon = ShotAim.SpreadDot(0f);
        for (int i = 0; i < request.Pellets.Length; i++)
        {
            var claim = request.Pellets[i];
            Vector3 pellet = spread.Next();
            if (claim.Target == 0 || !reports.TryGetValue(claim.Target, out var report) || !report.Target ||
                !report.MatchesSample(claim)) continue;
            var target = report.Target;
            var receiver = report.Health;
            var body = report.Body;
            var region = (HitRegion)claim.Region;
            if (!body.Matches(region, claim.Point, out Vector3 nearest, out float lateral)) continue;

            if (!scene.Clear(pose.Shoulder, request.Shoulder, target)) continue;
            Vector3 delta = claim.Point - request.Muzzle;
            float distance = delta.magnitude;
            if (!(distance <= shot.Range + 0.01f)) continue;

            // 枪管段上的贴身接触先于散布，不能让枪口后方的目标被向前发射的弹丸击中。
            Vector3 barrel = request.Muzzle - request.Shoulder;
            Vector3 fromShoulder = claim.Point - request.Shoulder;
            float depth = Vector3.Dot(fromShoulder, barrel.normalized);
            bool insideBarrel = depth >= 0f && depth <= barrel.magnitude &&
                (fromShoulder - depth * barrel.normalized).sqrMagnitude <= .0025f;
            Vector3 direction = insideBarrel ? barrel.normalized : delta.normalized;
            if (!insideBarrel && (!ShotAim.AllowsContact(divergence, distance, pellet, direction, epsilon) ||
                !scene.Clear(request.Shoulder, request.Muzzle, target))) continue;

            Vector3 start = insideBarrel ? request.Shoulder : request.Muzzle;
            if (!scene.Clear(start, claim.Point, target) ||
                (nearest - claim.Point).sqrMagnitude > .0001f && !scene.Clear(start, nearest, target)) continue;

            // 目标在回查期间可能已经转身。局部反应沿用复核姿态，世界弹道留给击倒和死亡。
            var reaction = (Direction: Quaternion.Inverse(body.Rotation) * direction, Lateral: lateral);
            impacts.Add(new BulletImpact(receiver, region, source.transform, shot, i, claim.Point, direction, reaction));
        }
        return impacts;
    }
}
