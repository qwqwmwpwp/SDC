using UnityEngine;

// 独立接管致死动作，按命中时的实际姿势决定死亡方向与进度。
internal sealed class DeathBehavior : InjuryBehavior
{
    private readonly InjuryMotionTiming[] timings;
    private bool startsLow, facingDown, startedDeath;
    private bool requested;
    private float startProgress;
    internal override bool Requested => requested;
    internal override bool InProgress => startedDeath;
    internal override bool IsTerminal => true;
    private uint sequence;
    private double started;
    private InjuryMotionTiming Timing => InjuryMotionTiming.Read(timings, BaseAnimation.Death, facingDown, startsLow);
    private float Elapsed => (float)(Time.timeAsDouble - started);

    private AnimationDemand Animation => AnimationDemand.Body(BaseAnimation.Death,
        new BodyProgress(facingDown, startsLow, sequence, Elapsed, Timing.duration));

    // 绑定死亡片段与胶囊落地时机。
    internal DeathBehavior(InjuryMotionTiming[] timings) : base(BehaviorParts.FullBody)
    {
        this.timings = timings;
    }

    // 记录致死时的实际姿态，尚未交接时不推进终止动作。
    internal void Request(bool low, bool faceDown, float standingProgress)
    {
        if (startedDeath || requested) return;
        requested = true;
        startsLow = low;
        facingDown = faceDown;
        startProgress = standingProgress;
    }

    // 首次接管时从对应的倒地进度衔接，重新启用时保留原时钟。
    internal override void Enter(in BehaviorDecision decision)
    {
        if (startedDeath) return;
        requested = false;
        startedDeath = true;
        sequence++;
        started = Time.timeAsDouble - (startsLow ? 0f : startProgress * Timing.lowPoseTime);
    }

    // 死亡落地后保持低胶囊。
    internal override BehaviorOutput Update()
    {
        CapsuleDemand capsule = startsLow || Elapsed >= Timing.lowPoseTime ? CapsuleDemand.Lower : CapsuleDemand.Keep;
        return new BehaviorOutput(Animation, capsule: capsule);
    }
}
