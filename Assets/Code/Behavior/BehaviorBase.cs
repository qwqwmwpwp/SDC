using System;

// 标记一个行为一次接管的全部身体部位。
[Flags]
public enum BehaviorParts
{
    UpperBody = 1,
    LowerBody = 2,
    FullBody = UpperBody | LowerBody
}

// 定义每轮一次的行为决策和交接回调，实例在角色存活期间复用。
public abstract class BehaviorBase
{
    // 固定需要的部位已经被预留时可以跳过评估，动态申请默认不作假设。
    internal virtual BehaviorParts RequiredParts => 0;
    internal virtual bool RequestValid => true;
    internal virtual bool BlocksEquipment => false;
    internal virtual bool IsTerminal => false;
    internal virtual bool InterruptsPose => false;

    // 返回本轮希望持有的部位，空决策表示不进入或自然结束。
    internal abstract BehaviorDecision Evaluate();

    // 仅在其他行为与当前占用冲突时判断是否让位。
    internal virtual bool CanBeInterruptedBy(BehaviorBase candidate) => true;

    // 只在首次取得槽位或动作替换时初始化运行状态。
    internal virtual void Enter(in BehaviorDecision decision) { }

    // 推进一次内部状态，并返回本帧需求供统一合成。
    internal virtual BehaviorOutput Update() => BehaviorOutput.Relaxed;

    // 清理本次已进入的动作。
    internal virtual void End() { }
}

// 只有会产生外部操作的行为才接收结果发布后的应用阶段。
internal interface IApplyBehavior
{
    // 推进已批准的操作，允许执行方同步撤回后续许可。
    void Apply();
}

// 依赖本帧最终模型姿态的行为可单独申请帧末提交。
internal interface ICommitBehavior
{
    // 在动画和约束求值后确认身份并消费本轮许可。
    void Commit();
}
