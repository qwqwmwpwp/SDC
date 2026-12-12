using UnityEngine;

// 独立接管致死动作，按命中时的实际姿势决定死亡方向与进度。
internal sealed class DeathBehavior : InjuryBehavior
{
    private readonly InjuryMotionTiming[] timings;
    private bool startsLow, facingDown, startedDeath;
    internal override bool InProgress => startedDeath;
    internal override bool IsTerminal => true;
    private uint sequence;
    private double started;
    private InjuryMotionTiming Timing => InjuryMotionTiming.Read(timings, BodyStage.Dying, facingDown, startsLow);
    private float Elapsed => (float)(Time.timeAsDouble - started);

    // 绑定死亡片段与胶囊落地时机。
    internal DeathBehavior(InjuryMotionTiming[] timings) : base(BehaviorParts.FullBody)
    {
        this.timings = timings;
    }

    // 只在首次接管时应用致死姿态，停用恢复后继续原来的死亡时钟。
    internal override void Enter(in BehaviorChanges changes)
    {
        if (startedDeath) return;
        var injury = changes.Injury;
        startsLow = injury.StartsLow;
        facingDown = injury.FaceDown;
        startedDeath = true;
        sequence++;
        started = Time.timeAsDouble - (startsLow ? 0f : injury.StartProgress * Timing.lowPoseTime);
    }

    // 死亡落地后保持低胶囊。
    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        CapsuleDemand capsule = startsLow || Elapsed >= Timing.lowPoseTime ? CapsuleDemand.Lower : CapsuleDemand.Keep;
        var progress = new BodyProgress(BodyStage.Dying, facingDown, startsLow, sequence, Elapsed, Timing.duration);
        return new BehaviorOutput(body: progress, capsule: capsule);
    }
}
