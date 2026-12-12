using UnityEngine;

// 活着的角色独占全身，按倒下、卧地、起身的顺序恢复控制。
internal sealed class KnockdownBehavior : InjuryBehavior
{
    private bool canRise;
    private readonly InjuryMotionTiming[] timings;
    private BodyStage stage;
    private uint sequence;
    private InjuryMotionTiming Fall => InjuryMotionTiming.Read(timings, BodyStage.Falling, FaceDown);
    private InjuryMotionTiming Rise => InjuryMotionTiming.Read(timings, BodyStage.GettingUp, FaceDown);
    private double started;
    private float groundSeconds;
    internal bool FaceDown { get; private set; }
    internal override bool InProgress => stage == BodyStage.Falling || stage == BodyStage.Grounded ||
        stage == BodyStage.GettingUp && Elapsed < Rise.duration;
    private float Elapsed => (float)(Time.timeAsDouble - started);
    internal float FallFraction => stage == BodyStage.Falling ? Mathf.Clamp01(Elapsed / Fall.duration) :
        stage == BodyStage.Grounded ? 1f : stage == BodyStage.GettingUp ? 1f - Mathf.Clamp01(Elapsed / Rise.duration) : 0f;
    internal float StandingFallProgress => stage == BodyStage.Falling ? Mathf.InverseLerp(0f, Fall.lowPoseTime, Elapsed) :
        stage == BodyStage.GettingUp ? 1f - Mathf.InverseLerp(Rise.lowPoseTime, Rise.duration, Elapsed) : 0f;
    internal bool IsLowPose => stage == BodyStage.Grounded ||
        (stage == BodyStage.Falling && Elapsed >= Fall.lowPoseTime) ||
        (stage == BodyStage.GettingUp && Elapsed < Rise.lowPoseTime);

    // 绑定共享动作标定。
    internal KnockdownBehavior(InjuryMotionTiming[] timings) : base(BehaviorParts.FullBody)
    {
        this.timings = timings;
    }

    // 只有新获准的击倒才初始化时钟，重新启用后续接已有的倒地进度。
    internal override void Enter(in BehaviorChanges changes)
    {
        var injury = changes.Injury;
        if (injury.Target != this) return;
        sequence++;
        started = Time.timeAsDouble;
        FaceDown = injury.FaceDown;
        groundSeconds = injury.Duration;
        stage = BodyStage.Falling;
        canRise = false;
    }

    // 死亡已接管实际姿态后结束倒地，临时停用不清除进度。
    internal void Clear() => stage = BodyStage.Standing;

    // 在本角色推进倒地动作前检查起身空间，卧地时间未满时跳过查询。
    internal void CaptureSpace(CharacterPosture posture)
    {
        bool due = stage == BodyStage.Grounded ? Elapsed >= groundSeconds :
            stage == BodyStage.Falling && Elapsed >= Fall.duration + groundSeconds;
        canRise = due && posture.CanStand();
    }

    // 卧地时收低胶囊，开始起身时恢复已确认可用的站立空间。
    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        Advance();
        CapsuleDemand capsule = stage == BodyStage.GettingUp ? CapsuleDemand.Stand :
            IsLowPose ? CapsuleDemand.Lower : CapsuleDemand.Keep;
        float duration = stage == BodyStage.GettingUp ? Rise.duration : Fall.duration;
        float time = stage == BodyStage.Grounded ? duration : Elapsed;
        var progress = new BodyProgress(stage, FaceDown, false, sequence, time, duration);
        return new BehaviorOutput(body: progress, capsule: capsule);
    }

    // 按累计时钟跨越倒地阶段，空间受阻时继续保持卧姿。
    private void Advance()
    {
        if (stage == BodyStage.Falling)
        {
            if (Elapsed < Fall.duration) return;
            stage = BodyStage.Grounded;
            started += Fall.duration;
        }
        if (stage == BodyStage.Grounded && canRise)
        {
            sequence++;
            stage = BodyStage.GettingUp;
            started = Time.timeAsDouble;
        }
    }
}
