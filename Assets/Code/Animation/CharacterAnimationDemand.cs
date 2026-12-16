using System;

// 各项骨骼约束的启用范围只由动画系统解释。
[Flags]
internal enum PoseDemand
{
    None = 0, Feet = 1, Body = 2, Hands = 4, Reaction = 8,
    Standing = Feet | Body | Hands | Reaction
}

// 标明本次需要交接的通道，未变通道仍能收到连续参数。
[Flags]
internal enum AnimationChanges { None = 0, Base = 1, Pose = 2, All = Base | Pose }

// 每个角色跟踪已合成的动画需求，以上一次成功提交的结果判断需求变化。
internal sealed class CharacterAnimationDemand
{
    private AnimationDemand submitted;
    private AnimationChanges pending = AnimationChanges.All;
    internal ReactionDemand? Reaction { get; private set; }

    // 接收本轮统一选择的局部反应，交付后不会在后续帧重复播放。
    internal void React(in ReactionDemand reaction) => Reaction = reaction;

    // 约束只随已选定的基础动作切换，不参与移动模式的选择。
    private static PoseDemand PoseFor(BaseAnimation basis) =>
        basis == BaseAnimation.FullBody ? PoseDemand.None : PoseDemand.Standing;

    // 将本帧最终需求与上次成功提交的通道逐项比较。
    internal AnimationChanges Compare(in AnimationDemand demand, out PoseDemand pose)
    {
        pose = PoseFor(demand.Base);
        if ((pose & PoseDemand.Reaction) == 0) Reaction = null;
        var changes = pending;
        if (demand.Base != submitted.Base || !demand.Progress.SameAction(submitted.Progress))
            changes |= AnimationChanges.Base;
        if (pose != PoseFor(submitted.Base)) changes |= AnimationChanges.Pose;
        return changes;
    }

    // 提交失败时保留完整重同步要求，避免控制器尚未就绪而漏掉首次交接。
    internal void Complete(in AnimationDemand demand, bool accepted)
    {
        pending = accepted ? AnimationChanges.None : AnimationChanges.All;
        if (accepted)
        {
            submitted = demand;
            Reaction = null;
        }
    }
}
