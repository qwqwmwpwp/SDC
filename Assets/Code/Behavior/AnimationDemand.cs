using System;
using UnityEngine;

// 描述行为需要的地面模式或全身动作阶段，行为不持有控制器状态。
internal enum BaseAnimation { FreeLocomotion, AimLocomotion, Knockdown, Grounded, GetUp, Death }

// 各项约束可独立撤回，实际权重由姿态模块维护。
[Flags]
internal enum PoseDemand
{
    None = 0, Feet = 1, Body = 2, Hands = 4, Reaction = 8,
    Standing = Feet | Body | Hands | Reaction
}

// 保存一次局部反应的角色空间参数，按命中时刻而非下次动画更新时刻开始衰减。
internal readonly struct ReactionDemand
{
    internal readonly HitRegion Region;
    internal readonly Vector3 Direction;
    internal readonly float Lateral;
    internal readonly bool Heavy;
    internal readonly double Started;

    // 固定命中方向和相对身体中心的横向偏移。
    internal ReactionDemand(HitRegion region, Vector3 direction, float lateral, bool heavy, double started)
    {
        Region = region;
        Direction = direction;
        Lateral = lateral;
        Heavy = heavy;
        Started = started;
    }
}

// 保存行为提供的全身动作方向、起始姿态与逻辑时间，秒数不参与切换判断。
internal readonly struct BodyProgress
{
    internal readonly bool FaceDown, StartsLow;
    internal readonly uint Sequence;
    internal readonly float Elapsed, Duration;

    // 用角色本次动作的编号区别同方向的重复动作。
    internal BodyProgress(bool faceDown, bool startsLow, uint sequence, float elapsed, float duration)
    {
        FaceDown = faceDown;
        StartsLow = startsLow;
        Sequence = sequence;
        Duration = duration;
        Elapsed = Mathf.Clamp(elapsed, 0f, duration);
    }

    // 持续更新动作时钟，只有动作身份变化才重新进入。
    internal bool SameAction(in BodyProgress other) =>
        Sequence == other.Sequence && FaceDown == other.FaceDown && StartsLow == other.StartsLow;
}

// 表示所需的组合，独立上身只在明确提供移动模式时请求覆盖。
internal readonly struct AnimationDemand
{
    private readonly BaseAnimation? requestedMode;
    internal BaseAnimation Base => requestedMode ?? BaseAnimation.FreeLocomotion;
    internal BaseAnimation? LocomotionOverride => requestedMode;
    internal readonly PoseDemand Pose;
    internal readonly BodyProgress Progress;

    internal static AnimationDemand Move => new AnimationDemand(BaseAnimation.FreeLocomotion, PoseDemand.Standing);
    internal static AnimationDemand Aim => new AnimationDemand(BaseAnimation.AimLocomotion, PoseDemand.Standing);
    internal static AnimationDemand Relaxed => new AnimationDemand(null, PoseDemand.Standing);

    // 空基础需求表示沿用下身，姿态掩码限定当前行为允许的约束。
    internal AnimationDemand(BaseAnimation? basis, PoseDemand pose, BodyProgress progress = default)
    {
        requestedMode = basis;
        Pose = pose;
        Progress = progress;
    }

    // 倒地类阶段独占基础动画并撤回上身与站立姿态。
    internal static AnimationDemand Body(BaseAnimation stage, BodyProgress progress) =>
        new AnimationDemand(stage, PoseDemand.None, progress);
}
