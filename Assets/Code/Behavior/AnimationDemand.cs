// 基础动作由下身或全身行为明确指定，定向移动与上身姿态相互独立。
internal enum BaseAnimation { FreeLocomotion, DirectionalLocomotion, FullBody }

// 上身姿态决定共享逻辑进度的推进方向，镜头需求单独传递。
internal enum UpperAnimation { None, Aim }

// 行为只交付动作种类和全身动作进度，片段、混合与骨骼约束由动画系统处理。
internal readonly struct AnimationDemand
{
    internal readonly BaseAnimation Base;
    internal readonly UpperAnimation Upper;
    internal readonly BodyProgress Progress;

    // 地面动作可以叠加独立上身姿态，全身动作沿用行为提供的唯一时钟。
    internal AnimationDemand(BaseAnimation basis, UpperAnimation upper = UpperAnimation.None,
        BodyProgress progress = default)
    {
        Base = basis;
        Upper = upper;
        Progress = progress;
    }
}
