using UnityEngine;

// 网络只核定射手的瞄准依据、观察时间和可用历史，命中规则由战场执行。
internal readonly struct CombatHitValidator
{
    internal static bool PlausibleAim(Vector3 priorAim, float elapsed, in WeaponShotOrigin pose,
        in CombatShotRequest request, double age)
    {
        if (!(Mathf.Abs(request.Forward.sqrMagnitude - 1f) < 0.001f &&
            Mathf.Abs(request.Motion.Aim.sqrMagnitude - 1f) < 0.001f &&
            Vector3.Dot(request.Motion.Aim, request.Sight) >= 0.98f)) return false;

        // 允许摄像机快速转向。不以根据本次请求构造的逻辑枪口反过来佐证自己的朝向。
        float gap = Mathf.Clamp(Mathf.Max(elapsed, (float)age), 0f, 0.2f);
        float minFacing = Mathf.Cos((50f + gap * 500f) * Mathf.Deg2Rad);
        return Vector3.Dot(priorAim, request.Sight) >= minFacing && request.Line.AllowsMuzzle(pose);
    }

    private readonly double maxAge, actionTime, viewTime;

    // 网络时钟包含接收端缓冲，只补充实际插值延迟。所有弹丸使用同一时刻的挡弹位置。
    internal CombatHitValidator(in CombatShotRequest request, double age)
    {
        maxAge = System.Math.Clamp(age + 0.18, MotionSync.IdleInterval, MotionSync.ShotHistoryWindow);
        double now = Time.unscaledTimeAsDouble;
        actionTime = System.Math.Clamp(request.Order.Time, now - maxAge, now);
        viewTime = System.Math.Max(now - maxAge, actionTime - request.ViewDelay);
    }

    // 仅有一个目标时射线都会跳过它。多目标时，不能通过申报另一颗弹的端点改变遮挡。
    internal void Include(in BattleShot round, PlayerSync sync, in ObservationWindow window)
    {
        if (sync == null || !sync.HasEntered || !round.Accepts(sync.Actor)) return;
        var actor = sync.Actor;
        bool claimed = round.TryGetClaim(actor.ActorId, out var claim);
        if ((!claimed || round.TargetCount > 1) && window.Contains(actionTime) &&
            sync.Bodies.TryAt(viewTime, window, out var blocker) && round.Scene.InRange(blocker.Feet))
            round.Scene.Add(actor, blocker.Body(actor));
        if (claimed && !actor.IsDead && sync.Bodies.TrySeen(claim, maxAge, actionTime, window, out var seen) &&
            round.Scene.InRange(seen.Feet)) round.AcceptTarget(actor, seen.Body(actor));
    }
}
