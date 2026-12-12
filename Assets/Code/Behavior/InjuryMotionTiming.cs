using System;

// 固定已序列化的八个动作标定槽，独立于动画状态编号。
internal enum BodyTimingSlot
{
    FallBack = 0, FallFront = 1, RiseBack = 2, RiseFront = 3,
    DeathBack = 4, DeathFront = 5, DeathSupine = 6, DeathProne = 7
}

// 行为和表现共享的动作时长及低姿分界，单位为秒。
[Serializable]
public struct InjuryMotionTiming
{
    public float duration, lowPoseTime;

    // 按阶段和姿态定位逻辑标定，卧地沿用倒下阶段的最后一帧。
    internal static BodyTimingSlot Slot(BaseAnimation stage, bool faceDown, bool low = false)
    {
        switch (stage)
        {
            case BaseAnimation.Knockdown:
            case BaseAnimation.Grounded:
                return faceDown ? BodyTimingSlot.FallFront : BodyTimingSlot.FallBack;
            case BaseAnimation.GetUp:
                return faceDown ? BodyTimingSlot.RiseFront : BodyTimingSlot.RiseBack;
            case BaseAnimation.Death:
                if (low) return faceDown ? BodyTimingSlot.DeathProne : BodyTimingSlot.DeathSupine;
                return faceDown ? BodyTimingSlot.DeathFront : BodyTimingSlot.DeathBack;
            default:
                throw new ArgumentOutOfRangeException(nameof(stage));
        }
    }

    // 纯逻辑角色没有片段时仍能推进碰撞姿态与动作阶段。
    internal static InjuryMotionTiming Read(InjuryMotionTiming[] timings, BaseAnimation stage, bool faceDown, bool low = false)
    {
        int index = (int)Slot(stage, faceDown, low);
        if (timings != null && index < timings.Length && timings[index].duration > 0f) return timings[index];
        return new InjuryMotionTiming { duration = 1f, lowPoseTime = 0.5f };
    }
}
