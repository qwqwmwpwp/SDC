// 表达身体部位与行为的对应关系，全身行为在两个部位共享同一实例。
public struct BehaviorSlots
{
    public BehaviorBase Upper { get; private set; }
    public BehaviorBase Lower { get; private set; }
    internal BehaviorBase SeparateLower => Lower != Upper ? Lower : null;
    internal bool FullBody => Upper != null && Upper == Lower;

    internal bool BlocksEquipment => Upper?.BlocksEquipment == true || SeparateLower?.BlocksEquipment == true;

    // 仅填入本次需要进入的部位，空位不覆盖正在持续的行为。
    internal BehaviorSlots(BehaviorBase upper, BehaviorBase lower)
    {
        Upper = upper;
        Lower = lower;
    }

    // 在释放冲突部位且通过执行复核后分配实际占用。
    internal void Assign(BehaviorBase behavior, BehaviorParts parts)
    {
        if ((parts & BehaviorParts.UpperBody) != 0) Upper = behavior;
        if ((parts & BehaviorParts.LowerBody) != 0) Lower = behavior;
    }

    // 读取指定实例实际占用的全部部位。
    internal BehaviorParts PartsOf(BehaviorBase behavior)
    {
        if (behavior == null) return 0;
        return (Upper == behavior ? BehaviorParts.UpperBody : 0) |
               (Lower == behavior ? BehaviorParts.LowerBody : 0);
    }

    // 全身行为离开任一部位时连同另一部位一起释放。
    internal void Release(BehaviorBase behavior)
    {
        if (Upper == behavior) Upper = null;
        if (Lower == behavior) Lower = null;
    }
}
