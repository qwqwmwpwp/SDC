using UnityEngine;

// 将逻辑上身进度转换为片段、时间参数和约束权重，不维护第二份动作时钟。
internal static class AimAnimation
{
    private static readonly int RaiseTime = Animator.StringToHash(RifleRaiseMotion.TimeParameter);

    // 混合权重与姿态约束从同一次归一化采样得到。
    internal static AnimationPlaybackRequest Sample(float phase)
    {
        var motion = phase >= 1f ? CharacterMotion.Aim : CharacterMotion.RifleRaise;
        return new AnimationPlaybackRequest(motion, timeParameter: RaiseTime, sample: phase,
            weight: RifleRaiseMotion.ShoulderWeight(phase));
    }
}
