using UnityEngine;

// 将全身阶段与起始姿态映射到控制器片段，片段的选择不影响行为时钟。
internal static class FullBodyAnimation
{
    // 进入或重绑时按逻辑进度定位，同一实例后续由控制器自然播放并保持末姿。
    internal static AnimationPlaybackRequest Request(BaseAnimation stage, in BodyProgress progress, float fade)
    {
        var slot = InjuryMotionTiming.Slot(stage, progress.FaceDown, progress.StartsLow);
        float entry = progress.Duration > 0f ? Mathf.Clamp01(progress.Elapsed / progress.Duration) : 0f;
        return new AnimationPlaybackRequest(CharacterMotionLayers.BodyAt(slot), fade, entry,
            progress.Duration, sequence: progress.Sequence);
    }
}
