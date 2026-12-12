using UnityEngine;

// 活着的角色独占全身，按倒下、卧地、起身的顺序恢复控制。
internal sealed class KnockdownBehavior : InjuryBehavior
{
    // 标识一次受伤倒地过程的控制阶段。
    private enum Stage { None, Falling, Grounded, GettingUp }
    private bool canRise;
    private bool requested, requestedFaceDown;
    private float requestedSeconds;
    internal override bool Requested => requested;
    private readonly InjuryMotionTiming[] timings;
    private Stage stage;
    private uint sequence;
    private InjuryMotionTiming Fall => InjuryMotionTiming.Read(timings, BaseAnimation.Knockdown, FaceDown);
    private InjuryMotionTiming Rise => InjuryMotionTiming.Read(timings, BaseAnimation.GetUp, FaceDown);
    private double started;
    private float groundSeconds;
    internal bool FaceDown { get; private set; }
    internal override bool InProgress => stage == Stage.Falling || stage == Stage.Grounded ||
        stage == Stage.GettingUp && Elapsed < Rise.duration;
    private float Elapsed => (float)(Time.timeAsDouble - started);
    internal float FallFraction => stage == Stage.Falling ? Mathf.Clamp01(Elapsed / Fall.duration) :
        stage == Stage.Grounded ? 1f : stage == Stage.GettingUp ? 1f - Mathf.Clamp01(Elapsed / Rise.duration) : 0f;
    internal float StandingFallProgress => stage == Stage.Falling ? Mathf.InverseLerp(0f, Fall.lowPoseTime, Elapsed) :
        stage == Stage.GettingUp ? 1f - Mathf.InverseLerp(Rise.lowPoseTime, Rise.duration, Elapsed) : 0f;
    internal bool IsLowPose => stage == Stage.Grounded ||
        (stage == Stage.Falling && Elapsed >= Fall.lowPoseTime) ||
        (stage == Stage.GettingUp && Elapsed < Rise.lowPoseTime);

    // 行为只发布方向、阶段与执行时间，卧地期间保持倒下末姿。
    private AnimationDemand Animation
    {
        get
        {
            bool rising = stage == Stage.GettingUp;
            bool grounded = stage == Stage.Grounded;
            BaseAnimation action = rising ? BaseAnimation.GetUp : grounded ? BaseAnimation.Grounded : BaseAnimation.Knockdown;
            float duration = rising ? Rise.duration : Fall.duration;
            return AnimationDemand.Body(action, new BodyProgress(FaceDown, false, sequence,
                grounded ? duration : Elapsed, duration));
        }
    }

    // 绑定共享动作标定。
    internal KnockdownBehavior(InjuryMotionTiming[] timings) : base(BehaviorParts.FullBody)
    {
        this.timings = timings;
    }

    // 只记录本批申请，拒绝前不会改变角色的倒地阶段或观察点。
    internal void Request(bool faceDown, float groundedSeconds)
    {
        requested = true;
        requestedFaceDown = faceDown;
        requestedSeconds = Mathf.Max(0f, groundedSeconds);
    }

    // 未获准的请求只参与本轮仲裁。
    internal void ClearRequest() => requested = false;

    // 获准时接管全身，停用后重新进入仍沿用原有进度。
    internal override void Enter(in BehaviorDecision decision)
    {
        if (!requested) return;
        requested = false;
        sequence++;
        started = Time.timeAsDouble;
        FaceDown = requestedFaceDown;
        groundSeconds = requestedSeconds;
        stage = Stage.Falling;
        canRise = false;
    }

    // 在本角色推进倒地动作前检查起身空间，卧地时间未满时跳过查询。
    internal void CaptureSpace(CharacterPosture posture)
    {
        bool due = stage == Stage.Grounded ? Elapsed >= groundSeconds :
            stage == Stage.Falling && Elapsed >= Fall.duration + groundSeconds;
        canRise = due && posture.CanStand();
    }

    // 卧地时收低胶囊，开始起身时恢复已确认可用的站立空间。
    internal override BehaviorOutput Update()
    {
        Advance();
        CapsuleDemand capsule = stage == Stage.GettingUp ? CapsuleDemand.Stand :
            IsLowPose ? CapsuleDemand.Lower : CapsuleDemand.Keep;
        return new BehaviorOutput(Animation, capsule: capsule);
    }

    // 按累计时钟跨越倒地阶段，空间受阻时继续保持卧姿。
    private void Advance()
    {
        if (stage == Stage.Falling)
        {
            if (Elapsed < Fall.duration) return;
            stage = Stage.Grounded;
            started += Fall.duration;
        }
        if (stage == Stage.Grounded && canRise)
        {
            sequence++;
            stage = Stage.GettingUp;
            started = Time.timeAsDouble;
        }
    }
}
