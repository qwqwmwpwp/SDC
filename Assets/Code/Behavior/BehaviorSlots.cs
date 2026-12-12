// 记录已经分配的行为实例，同一全身行为只接受一次生命周期回调。
public struct BehaviorSlots
{
    public BehaviorBase Upper { get; private set; }
    public BehaviorBase Lower { get; private set; }
    internal BehaviorBase SeparateLower => Lower != Upper ? Lower : null;
    internal bool FullBody => Upper != null && Upper == Lower;

    internal bool BlocksEquipment => Upper?.BlocksEquipment == true || SeparateLower?.BlocksEquipment == true;

    // 读取指定实例实际占用的全部部位。
    internal BehaviorParts PartsOf(BehaviorBase behavior)
    {
        if (behavior == null) return 0;
        return (Upper == behavior ? BehaviorParts.UpperBody : 0) |
               (Lower == behavior ? BehaviorParts.LowerBody : 0);
    }

    // 只在当前组合的副本上询问仍有效的占用者，全部同意后一起让位。
    internal bool TryReleaseFor(in BehaviorDecision decision)
    {
        BehaviorBase upper = (decision.Parts & BehaviorParts.UpperBody) != 0 ? Upper : null;
        BehaviorBase lower = (decision.Parts & BehaviorParts.LowerBody) != 0 ? Lower : null;
        BehaviorBase candidate = decision.Behavior;
        // 终止状态必须接管全身，普通申请由每个冲突者按自身阶段独立裁决。
        if (!candidate.IsTerminal)
        {
            if (upper != null && upper != candidate && !upper.CanBeInterruptedBy(candidate)) return false;
            if (lower != null && lower != upper && lower != candidate && !lower.CanBeInterruptedBy(candidate))
                return false;
        }

        Release(upper);
        Release(lower);
        Release(candidate);
        return true;
    }

    // 在已释放冲突部位的组合中写入一个行为。
    internal void Assign(in BehaviorDecision decision)
    {
        if ((decision.Parts & BehaviorParts.UpperBody) != 0) Upper = decision.Behavior;
        if ((decision.Parts & BehaviorParts.LowerBody) != 0) Lower = decision.Behavior;
    }

    // 全身行为离开任一部位时连同另一部位一起释放。
    internal void Release(BehaviorBase behavior)
    {
        if (Upper == behavior) Upper = null;
        if (Lower == behavior) Lower = null;
    }
}
