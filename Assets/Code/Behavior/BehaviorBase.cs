using System;

// 同一行为一次申请的全部身体部位。
[Flags]
public enum BehaviorParts
{
    UpperBody = 1,
    LowerBody = 2,
    FullBody = UpperBody | LowerBody
}

// 判断阶段只读行为状态，进入、续接、推进和退出统一由角色的状态机触发。
public abstract class BehaviorBase
{
    internal virtual bool BlocksEquipment => false;
    internal virtual bool InterruptsPose => false;

    // 从当前状态和本轮意愿生成申请，空值表示无需进入或已经自然结束。
    internal abstract BehaviorRequest Evaluate(in BehaviorInput input);

    // 仅当仍在运行的行为与其他申请冲突时询问能否让位。
    internal virtual bool CanBeInterruptedBy(BehaviorBase candidate) => true;

    // 进入及续接均复核仍可能撤销的条件，不重新进行行为竞争。
    internal virtual bool IsValid(in BehaviorPlan plan) => true;

    // 交接后仍可能失去执行条件。失效时由状态机释放占用，不在当帧重新竞争。
    internal virtual bool CanContinue() => true;

    // 只在新动作实际接管时初始化运行状态。
    internal virtual void Enter(in BehaviorPlan plan) { }

    // 续接只刷新获准的本轮参数，保留动作身份和进度。
    internal virtual void Continue(in BehaviorPlan plan) { }

    // 仅使用已批准的动作和实时连续参数推进一次。
    internal abstract BehaviorOutput Update(in BehaviorFrame frame);

    // 释放本次运行的状态，未进入的申请不会触发退出。
    internal virtual void Exit() { }
}

// 表达身体部位与行为的对应关系，全身行为在两个部位共享同一实例。
public struct BehaviorSlots
{
    public BehaviorBase Upper { get; private set; }
    public BehaviorBase Lower { get; private set; }
    internal readonly BehaviorBase SeparateLower => Lower != Upper ? Lower : null;
    internal readonly bool FullBody => Upper != null && Upper == Lower;

    internal readonly bool BlocksEquipment => Upper?.BlocksEquipment == true || SeparateLower?.BlocksEquipment == true;

    // 全身目标在两个部位保存同一实例，空位表示目标不占用该部位。
    internal BehaviorSlots(BehaviorBase upper, BehaviorBase lower)
    {
        Upper = upper;
        Lower = lower;
    }

    // 全身与分部占用互换时，即使一个槽位仍指向原实例，两个部位也要一起交接。
    internal readonly BehaviorParts ChangesTo(in BehaviorSlots target)
    {
        if (FullBody != target.FullBody) return BehaviorParts.FullBody;
        return (Upper != target.Upper ? BehaviorParts.UpperBody : 0) |
               (Lower != target.Lower ? BehaviorParts.LowerBody : 0);
    }

    // 在释放冲突部位且通过执行复核后分配实际占用。
    internal void Assign(BehaviorBase behavior, BehaviorParts parts)
    {
        if ((parts & BehaviorParts.UpperBody) != 0) Upper = behavior;
        if ((parts & BehaviorParts.LowerBody) != 0) Lower = behavior;
    }

    // 全身行为离开任一部位时连同另一部位一起释放。
    internal void Release(BehaviorBase behavior)
    {
        if (Upper == behavior) Upper = null;
        if (Lower == behavior) Lower = null;
    }
}
