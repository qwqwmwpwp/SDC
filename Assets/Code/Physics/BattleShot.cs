using System;
using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using UnityEngine;
using UnityEngine.Pool;

// 一次发射的实际肩点、枪口、观察方向和汇聚方向。和逻辑枪口对照时只需要这些几何信息。
internal readonly struct ShotLine
{
    internal readonly Vector3 Shoulder, Muzzle, Sight, Forward;

    internal ShotLine(Vector3 shoulder, Vector3 muzzle, Vector3 sight, Vector3 forward)
    {
        Shoulder = shoulder;
        Muzzle = muzzle;
        Sight = sight;
        Forward = forward;
    }

    internal bool AllowsMuzzle(in WeaponShotOrigin pose)
    {
        Vector3 barrel = Muzzle - Shoulder;
        return ShotAim.MuzzleInFront(barrel, Sight) &&
            ShotAim.AllowsDirection(Sight, Forward) &&
            Vector3.Distance(Shoulder, pose.Shoulder) <= 0.5f &&
            Vector3.Distance(Muzzle, pose.Muzzle.position) <= 1.1f &&
            barrel.magnitude <= Vector3.Distance(pose.Muzzle.position, pose.Shoulder) + 0.65f;
    }
}

// 一颗弹丸的一次接触。跨端时附带所见的位置样本，直接提交时样本编号留空。
internal struct CombatContact
{
    public uint Target, MotionEpoch, First, Last;
    public float Fraction;
    public byte Region;
    public Vector3 Point;
}

// 战场统一复核真人射击。调用者提供这一发的候选目标和阻挡位置，判定不访问会话、镜头或模型。
internal readonly ref struct BattleShot
{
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

    private readonly Player source;
    private readonly ShotLine line;
    private readonly WeaponShot shot;
    private readonly ReadOnlySpan<CombatContact> pellets;
    private readonly Dictionary<uint, Report> reports;
    internal readonly CombatRay Scene;
    internal int TargetCount => reports.Count;

    internal BattleShot(Player source, ShotLine line, WeaponShot shot, ReadOnlySpan<CombatContact> pellets)
    {
        this.source = source;
        this.line = line;
        this.shot = shot;
        this.pellets = pellets;
        reports = DictionaryPool<uint, Report>.Get();
        foreach (var hit in pellets)
            if (hit.Target != 0) reports.TryAdd(hit.Target, new Report { Sample = hit });
        Scene = new CombatRay(source, line.Muzzle, shot.Range);
    }

    public void Dispose()
    {
        Scene.Dispose();
        DictionaryPool<uint, Report>.Release(reports);
    }

    internal bool Accepts(Player actor) => actor && actor != source && actor.isActiveAndEnabled &&
        actor.gameObject.scene == source.gameObject.scene;

    internal bool TryGetClaim(uint id, out CombatContact claim)
    {
        bool found = reports.TryGetValue(id, out var report);
        claim = report.Sample;
        return found;
    }

    // 友方仍挡弹，只有活着的敌人可以作为伤害接收者。
    internal void AcceptTarget(Player actor, in CombatBody body)
    {
        if (!reports.TryGetValue(actor.ActorId, out var report) || actor.IsDead ||
            !actor.TryGetComponent(out CharacterHealth receiver) || !receiver.isActiveAndEnabled ||
            receiver.Faction == source.Faction) return;
        report.Target = actor;
        report.Health = receiver;
        report.Body = body;
        reports[actor.ActorId] = report;
    }

    // 每个弹丸都要推进散布序列，落空和证据不足的弹丸不补算。
    internal BulletImpacts Resolve(in WeaponShotOrigin pose)
    {
        BulletImpacts impacts = default;
        var scene = Scene;
        Physics.SyncTransforms();
        var spread = new ShotSpread(shot, line.Forward);
        float divergence = ShotAim.Divergence(line.Forward, line.Sight);
        float epsilon = ShotAim.SpreadDot(0f);
        for (int i = 0; i < pellets.Length; i++)
        {
            var claim = pellets[i];
            Vector3 pellet = spread.Next();
            if (claim.Target == 0 || !reports.TryGetValue(claim.Target, out var report) || !report.Target ||
                !report.MatchesSample(claim)) continue;
            var target = report.Target;
            var receiver = report.Health;
            var body = report.Body;
            var region = (HitRegion)claim.Region;
            if (!body.Matches(region, claim.Point, out Vector3 nearest, out float lateral)) continue;

            if (!scene.Clear(pose.Shoulder, line.Shoulder, target)) continue;
            Vector3 delta = claim.Point - line.Muzzle;
            float distance = delta.magnitude;
            if (!(distance <= shot.Range + 0.01f)) continue;

            // 枪管段上的贴身接触先于散布，不能让枪口后方的目标被向前发射的弹丸击中。
            Vector3 barrel = line.Muzzle - line.Shoulder;
            Vector3 fromShoulder = claim.Point - line.Shoulder;
            float depth = Vector3.Dot(fromShoulder, barrel.normalized);
            bool insideBarrel = depth >= 0f && depth <= barrel.magnitude &&
                (fromShoulder - depth * barrel.normalized).sqrMagnitude <= .0025f;
            Vector3 direction = insideBarrel ? barrel.normalized : delta.normalized;
            if (!insideBarrel && (!ShotAim.AllowsContact(divergence, distance, pellet, direction, epsilon) ||
                !scene.Clear(line.Shoulder, line.Muzzle, target))) continue;

            Vector3 start = insideBarrel ? line.Shoulder : line.Muzzle;
            if (!scene.Clear(start, claim.Point, target) ||
                (nearest - claim.Point).sqrMagnitude > .0001f && !scene.Clear(start, nearest, target)) continue;

            // 目标在回查期间可能已经转身。局部反应沿用复核姿态，世界弹道留给击倒和死亡。
            var reaction = (Direction: Quaternion.Inverse(body.Rotation) * direction, Lateral: lateral);
            impacts.Add(new BulletImpact(receiver, region, source.transform, shot, i, claim.Point, direction, reaction));
        }
        return impacts;
    }
}
