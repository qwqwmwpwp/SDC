// 保存上下半身槽位归属，同一全身行为可同时占用两者。
public struct BehaviorSlots
{
    internal BehaviorRequest UpperRequest { get; private set; }
    internal BehaviorRequest LowerRequest { get; private set; }
    public BehaviorBase Upper => UpperRequest?.Behavior;
    public BehaviorBase Lower => LowerRequest?.Behavior;
    internal BehaviorBase SeparateLower => Lower != Upper ? Lower : null;
    internal BehaviorRequest SeparateLowerRequest => LowerRequest != UpperRequest ? LowerRequest : null;

    // 判断下一组合是否延续同一份获批申请。
    internal bool Retains(BehaviorRequest request) =>
        request != null && (UpperRequest == request || LowerRequest == request);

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
            UpperRequest = (parts & BehaviorParts.UpperBody) != 0 ? UpperRequest : null,
            LowerRequest = (parts & BehaviorParts.LowerBody) != 0 ? LowerRequest : null
        };
    }

    // 将行为放入其申请的全部槽位。
    internal void Assign(BehaviorRequest request)
    {
        if ((request.Parts & BehaviorParts.UpperBody) != 0)
            UpperRequest = request;
        if ((request.Parts & BehaviorParts.LowerBody) != 0)
            LowerRequest = request;
    }

    // 释放指定行为占用的全部槽位。
    internal void Release(BehaviorBase behavior)
    {
        if (Upper == behavior)
            UpperRequest = null;
        if (Lower == behavior)
            LowerRequest = null;
    }
}
