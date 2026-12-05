// 保存上下半身槽位归属，同一全身行为可同时占用两者。
public struct BehaviorSlots
{
    public BehaviorBase Upper { get; private set; }
    public BehaviorBase Lower { get; private set; }
    internal BehaviorBase SeparateLower => Lower != Upper ? Lower : null;

    // 判断指定实例是否占用本组合中的任一槽位。
    internal bool Contains(BehaviorBase behavior)
    {
        return behavior != null && (Upper == behavior || Lower == behavior);
    }

    // 取出与申请部位重叠的占用者，供调度器检查打断许可。
    internal BehaviorSlots OccupantsOf(BehaviorParts parts)
    {
        return new BehaviorSlots
        {
            Upper = (parts & BehaviorParts.UpperBody) != 0 ? Upper : null,
            Lower = (parts & BehaviorParts.LowerBody) != 0 ? Lower : null
        };
    }

    // 将行为放入其申请的全部槽位。
    internal void Assign(BehaviorBase behavior)
    {
        if ((behavior.Parts & BehaviorParts.UpperBody) != 0)
            Upper = behavior;
        if ((behavior.Parts & BehaviorParts.LowerBody) != 0)
            Lower = behavior;
    }

    // 释放指定行为占用的全部槽位。
    internal void Release(BehaviorBase behavior)
    {
        if (Upper == behavior)
            Upper = null;
        if (Lower == behavior)
            Lower = null;
    }
}
