using UnityEngine;

// 独立接管致死动作，按命中时的实际姿势选择死亡片段并保持最后一帧。
internal sealed class DeathBehavior : InjuryBehavior
{
    private readonly CharacterPosture posture;
    private readonly InjuryMotionTiming[] timings;
    private CharacterMotion motion;
    private double started;
    private InjuryMotionTiming Timing => InjuryMotionTiming.Read(timings, motion);
    private float Elapsed => (float)(Time.timeAsDouble - started);
    public override ActionIntent Animation => new ActionIntent(CharacterAction.Death, motion, Elapsed, Timing.duration);

    // 绑定尸体碰撞形态与死亡片段的落地时机。
    internal DeathBehavior(CharacterPosture posture, InjuryMotionTiming[] timings) : base(BehaviorParts.FullBody)
    {
        this.posture = posture;
        this.timings = timings;
    }

    // 站姿死亡按来向倒下，低姿死亡从原来的仰卧或俯卧方向收势。
    internal void Begin(bool low, bool faceDown, float standingProgress)
    {
        motion = low
            ? (faceDown ? CharacterMotion.DeathProne : CharacterMotion.DeathSupine)
            : (faceDown ? CharacterMotion.DeathFront : CharacterMotion.DeathBack);
        // 站起一半或倒下一半时，从对应的死亡进度衔接，避免身体先弹回站直。
        started = Time.timeAsDouble - (low ? 0f : standingProgress * Timing.lowPoseTime);
        if (low) posture.Lower();
    }

    // 死亡落地后保持低胶囊。
    public override void Update()
    {
        if (Elapsed >= Timing.lowPoseTime)
            posture.Lower();
    }

    // 已死亡的角色不会再交出行为槽位。
    public override bool CanExit(BehaviorExitRequest request) => false;
}
