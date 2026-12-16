using UnityEngine;

// 每个角色只在死亡后创建一次，保留首次接管的姿态和时钟。
internal sealed class DeathBehavior : InjuryBehavior
{
    private readonly MotionRule brake;
    private readonly InjuryMotionTiming timing;
    private readonly bool facingDown, startsLow;
    private readonly float offset;
    private double? started;

    // 从最后一次实际执行的姿态切入。倒地已超过 15% 时保持原朝向，避免中途翻身。
    internal DeathBehavior(InjuryMotionTiming[] timings, MotionRule brake, Vector3 direction, in BodyProgress pose)
    {
        this.brake = brake;
        float progress = 0f;
        facingDown = direction.z > 0f;
        if (pose.FallFraction is float fraction)
        {
            if (fraction > 0.15f) facingDown = pose.FaceDown;
            float low = InjuryMotionTiming.Read(timings, pose.Stage, pose.FaceDown).lowPoseTime;
            bool rising = pose.Stage == BodyStage.GettingUp;
            startsLow = pose.Stage == BodyStage.Grounded || (rising ? pose.Elapsed < low : pose.Elapsed >= low);
            if (!startsLow)
                progress = rising ? 1f - Mathf.InverseLerp(low, pose.Duration, pose.Elapsed) :
                    Mathf.InverseLerp(0f, low, pose.Elapsed);
        }
        timing = InjuryMotionTiming.Read(timings, BodyStage.Dying, facingDown, startsLow);
        offset = progress * timing.lowPoseTime;
    }

    // 死亡由角色入口直接交付，不参与普通行为竞争。
    internal override BehaviorRequest Evaluate(in BehaviorInput input) => default;

    // 重新启用时沿用首次接管的时钟。
    internal override void Enter(in BehaviorPlan plan) => started ??= Time.timeAsDouble - offset;

    // 同一份进度决定碰撞姿态、动画和帧末的休眠检查。
    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        float elapsed = (float)(Time.timeAsDouble - started.Value);
        var progress = new BodyProgress(BodyStage.Dying, facingDown, startsLow, 1, elapsed, timing.duration);
        var capsule = startsLow || elapsed >= timing.lowPoseTime ? CapsuleDemand.Lower : CapsuleDemand.Keep;
        return new BehaviorOutput(new AnimationDemand(BaseAnimation.FullBody, progress: progress),
            rule: brake, capsule: capsule);
    }
}
