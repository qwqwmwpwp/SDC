// 上身姿态决定共享逻辑进度的推进方向，镜头需求单独传递。
internal enum UpperAnimation { None, Aim }

// 行为只交付上身意愿和全身动作进度，片段、混合与骨骼约束由动画系统处理。
internal readonly struct AnimationDemand
{
    internal readonly UpperAnimation Upper;
    internal readonly BodyProgress Progress;

    // 地面动作可以叠加独立上身姿态，全身动作沿用行为提供的唯一时钟。
    internal AnimationDemand(UpperAnimation upper = UpperAnimation.None,
        BodyProgress progress = default)
    {
        Upper = upper;
        Progress = progress;
    }
}
