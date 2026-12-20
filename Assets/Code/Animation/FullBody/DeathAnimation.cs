using UnityEngine;

// 只控制死亡起势。动作进度来自实际求值的基础层，失去支撑或片段不可用时立即让出骨骼。
internal sealed class DeathAnimation
{
    private readonly AnimationPlayback playback;
    private readonly CharacterMotion motion;
    private readonly float releasePhase;
    private readonly double deadline;

    internal DeathAnimation(AnimationPlayback playback, Vector3 direction, BodyStage previous, bool supported,
        Vector3 velocity, float fade)
    {
        this.playback = playback;
        motion = direction.z > 0f ? CharacterMotion.DeathFront : CharacterMotion.DeathBack;
        if (!supported || previous != BodyStage.Standing || !playback.Bind(out _) || !playback.HasDeathIntro(motion))
            return;

        // 无起势时保留最后一次实际混合的姿势，直接采样交给布娃娃。
        if (playback.ClearMovement()) fade = 0f;
        // 两段起势均在触地前交接，奔跑时缩短起势以保留前冲。
        float speed = new Vector2(velocity.x, velocity.z).magnitude;
        releasePhase = Mathf.Lerp(0.28f, 0.13f, Mathf.InverseLerp(0f, 5f, speed));
        deadline = Time.timeAsDouble + 0.4; // 图被裁剪、停播或重绑时不能无限等待。
        playback.SetParameters(new AnimationPlaybackRequest(CharacterMotion.Aim, weight: 0f));
        playback.Submit(new AnimationPlaybackRequest(motion, Mathf.Min(fade, 0.08f)));
    }

    // 在本帧 Animator 求值后读取，未开始起势时不依赖控制器状态。
    internal bool CanRelease(bool supported)
    {
        if (releasePhase == 0f || !supported || !playback.CanSubmit || Time.timeAsDouble >= deadline)
            return true;
        var sample = playback.ReadBase();
        return sample.Fading ? sample.Destination != motion || sample.NextTime >= releasePhase :
            sample.Source != motion || sample.Time >= releasePhase;
    }
}
