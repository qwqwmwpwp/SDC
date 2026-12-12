using System;

// 同一实例保持相同部位时默认续接，动作身份变化时显式要求重新进入。
internal readonly struct BehaviorDecision
{
    internal readonly BehaviorBase Behavior;
    internal readonly BehaviorParts Parts;
    internal readonly bool Restart;
    internal bool Finished => Behavior == null;

    // 绑定行为和本轮需要原子占用的部位，空决策使用 default。
    internal BehaviorDecision(BehaviorBase behavior, BehaviorParts parts, bool restart = false)
    {
        if (parts == 0 || (parts & ~BehaviorParts.FullBody) != 0)
            throw new ArgumentOutOfRangeException(nameof(parts));
        Behavior = behavior ?? throw new ArgumentNullException(nameof(behavior));
        if (behavior.IsTerminal && parts != BehaviorParts.FullBody)
            throw new ArgumentException("终止行为必须同时接管全身。", nameof(parts));
        Parts = parts;
        Restart = restart;
    }
}

// 保存角色本次仲裁的结果，交接前只预留部位。
internal struct BehaviorPlan
{
    internal BehaviorDecision Upper { get; private set; }
    internal BehaviorDecision Lower { get; private set; }
    internal BehaviorParts Occupied => Upper.Parts | Lower.Parts;

    // 把已通过全部冲突检查的申请一次写入相关部位。
    internal void Add(in BehaviorDecision request)
    {
        if ((request.Parts & BehaviorParts.UpperBody) != 0) Upper = request;
        if ((request.Parts & BehaviorParts.LowerBody) != 0) Lower = request;
    }
}
