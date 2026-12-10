using UnityEngine;

// 活着的角色独占全身，按倒下、卧地、起身的顺序恢复控制。
internal sealed class KnockdownBehavior : InjuryBehavior
{
    // 标识一次受伤倒地过程的控制阶段。
    private enum Stage { None, Falling, Grounded, GettingUp, Recovered }
    private readonly CharacterPosture posture;
    private readonly InjuryMotionTiming[] timings;
    private Stage stage;
    private double started;
    private float groundSeconds;
    internal bool FaceDown { get; private set; }
    internal bool InProgress => stage == Stage.Falling || stage == Stage.Grounded || stage == Stage.GettingUp;
    private CharacterMotion Fall => FaceDown ? CharacterMotion.KnockdownFront : CharacterMotion.KnockdownBack;
    private CharacterMotion Rise => FaceDown ? CharacterMotion.GetUpFront : CharacterMotion.GetUpBack;
    private float Elapsed => (float)(Time.timeAsDouble - started);
    // 读取当前控制器中指定全身片段的时长和姿势分界。
    private InjuryMotionTiming Timing(CharacterMotion motion) => InjuryMotionTiming.Read(timings, motion);
    internal float FallFraction => stage == Stage.Falling ? Mathf.Clamp01(Elapsed / Timing(Fall).duration) :
        stage == Stage.Grounded ? 1f : stage == Stage.GettingUp ? 1f - Mathf.Clamp01(Elapsed / Timing(Rise).duration) : 0f;
    internal float StandingFallProgress => stage == Stage.Falling ? Mathf.InverseLerp(0f, Timing(Fall).lowPoseTime, Elapsed) :
        stage == Stage.GettingUp ? 1f - Mathf.InverseLerp(Timing(Rise).lowPoseTime, Timing(Rise).duration, Elapsed) : 0f;
    internal bool IsLowPose => stage == Stage.Grounded ||
        (stage == Stage.Falling && Elapsed >= Timing(Fall).lowPoseTime) ||
        (stage == Stage.GettingUp && Elapsed < Timing(Rise).lowPoseTime);

    // 使用当前片段的真实时长，卧地停在倒地末姿。
    public override ActionIntent Animation
    {
        get
        {
            CharacterMotion motion = stage == Stage.GettingUp || stage == Stage.Recovered ? Rise : Fall;
            float duration = Timing(motion).duration;
            return new ActionIntent(CharacterAction.Knockdown, motion, stage == Stage.Grounded ? duration : Elapsed, duration);
        }
    }

    // 绑定角色的碰撞姿态和控制器片段时长。
    internal KnockdownBehavior(CharacterPosture posture, InjuryMotionTiming[] timings) : base(BehaviorParts.FullBody)
    {
        this.posture = posture;
        this.timings = timings;
    }

    // 固定本次倒向和卧地时间，后续非致命命中不重置阶段。
    internal void Begin(bool faceDown, float groundedSeconds)
    {
        FaceDown = faceDown;
        groundSeconds = Mathf.Max(0f, groundedSeconds);
        stage = Stage.Falling;
        started = Time.timeAsDouble;
    }

    // 落地后收低胶囊，站立空间足够才开始起身并保留该空间。
    public override void Update()
    {
        if (stage == Stage.Falling)
        {
            if (IsLowPose) posture.Lower();
            if (Elapsed < Timing(Fall).duration) return;
            stage = Stage.Grounded;
            started += Timing(Fall).duration;
        }
        if (stage == Stage.Grounded && Elapsed >= groundSeconds && posture.TryStand())
        {
            stage = Stage.GettingUp;
            started = Time.timeAsDouble;
        }
        if (stage == Stage.GettingUp && Elapsed >= Timing(Rise).duration) stage = Stage.Recovered;
    }

    // 起身片段完成后才允许普通行为恢复。
    public override bool CanExit(BehaviorExitRequest request) => stage == Stage.Recovered;
}
