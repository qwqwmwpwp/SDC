using UnityEngine;

// 只控制死亡起势。动作进度来自实际求值的基础层，失去支撑或片段不可用时立即让出骨骼。
internal sealed class DeathAnimation
{
    private readonly AnimationPlayback playback;
    private readonly CharacterMotion motion;
    private readonly float releasePhase;
    private readonly double deadline;
    internal bool HasIntro => releasePhase > 0f;

    internal DeathAnimation(AnimationPlayback playback, LocomotionAnimation locomotion, Vector3 direction,
        BodyStage previous, bool supported, Vector3 velocity, float fade)
    {
        this.playback = playback;
        motion = direction.z > 0f ? CharacterMotion.DeathFront : CharacterMotion.DeathBack;
        if (!supported || previous != BodyStage.Standing || !playback.Bind(out bool firstPose) || !playback.HasDeathIntro(motion))
            return;

        // 无起势时沿用最后的混合姿势。起势可用时在同一个淡入窗口内交还移动层。
        if (firstPose) locomotion.Reset();
        playback.ClearUpper();
        float introFade = locomotion.BeginFullBody(firstPose ? 0f : Mathf.Min(fade, 0.08f));
        playback.PlayBase(motion, introFade);
        // 两段起势均在触地前交接，奔跑时缩短起势以保留前冲。
        float speed = new Vector2(velocity.x, velocity.z).magnitude;
        releasePhase = Mathf.Lerp(0.28f, 0.13f, Mathf.InverseLerp(0f, 5f, speed));
        deadline = Time.timeAsDouble + 0.4; // 图被裁剪、停播或重绑时不能无限等待。
    }

    // 在本帧 Animator 求值后读取，未开始起势时不依赖控制器状态。
    internal bool CanRelease(bool supported)
    {
        return !HasIntro || !supported || !playback.CanSubmit || Time.timeAsDouble >= deadline ||
            !playback.PlayingBefore(motion, releasePhase);
    }
}
