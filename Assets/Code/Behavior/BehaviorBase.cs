using System;

// 同一行为一次申请的全部身体部位。
[Flags]
public enum BehaviorParts
{
    UpperBody = 1,
    LowerBody = 2,
    FullBody = UpperBody | LowerBody
}

// 仲裁只读行为状态，进入、推进与退出只能由执行模块触发。
public abstract class BehaviorBase
{
    internal virtual bool BlocksEquipment => false;
    internal virtual bool IsTerminal => false;
    internal virtual bool InterruptsPose => false;

    // 从当前状态和本轮意愿生成申请，空值表示无需进入或已经自然结束。
    internal abstract BehaviorRequest Evaluate(in CharacterInputFrame input);

    // 仅当仍在运行的行为与其他申请冲突时询问能否让位。
    internal virtual bool CanBeInterruptedBy(BehaviorBase candidate) => true;

    // 进入及续接均复核仍可能撤销的条件，不重新进行行为竞争。
    internal virtual bool IsValid(in BehaviorChanges changes) => true;

    // 只在新动作实际接管时初始化运行状态。
    internal virtual void Enter(in BehaviorChanges changes) { }

    // 仅使用已批准的动作和实时连续参数推进一次。
    internal abstract BehaviorOutput Update(in BehaviorFrame frame);

    // 释放本次运行的状态，未进入的申请不会触发退出。
    internal virtual void End() { }
}
