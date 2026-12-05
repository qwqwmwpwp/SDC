using System;

// 管理单个角色的上下半身行为，在帧末审批并在下一帧执行交接。
public class BehaviorSystem
{
    private readonly BehaviorBase defaultLowerBody;
    private readonly BehaviorBase[] candidates;
    private BehaviorSlots current;
    private BehaviorSlots next;
    private bool isActive;

    public BehaviorSlots Current => current;

    // 保存独立的下半身默认行为和按审批顺序排列的候选实例。
    public BehaviorSystem(BehaviorBase defaultLowerBody, params BehaviorBase[] candidates)
    {
        this.defaultLowerBody = defaultLowerBody ?? throw new ArgumentNullException(nameof(defaultLowerBody));
        if (defaultLowerBody.Parts != BehaviorParts.LowerBody)
            throw new ArgumentException("默认行为必须只占用下半身。", nameof(defaultLowerBody));
        if (candidates == null)
            throw new ArgumentNullException(nameof(candidates));
        foreach (BehaviorBase candidate in candidates)
        {
            if (candidate == null || candidate == defaultLowerBody)
                throw new ArgumentException("候选列表不能包含空值或默认行为。", nameof(candidates));
        }
        this.candidates = (BehaviorBase[])candidates.Clone();
    }

    // 启用调度，为首次更新安排默认下半身行为。
    public void Start()
    {
        if (isActive)
            return;

        isActive = true;
        if (defaultLowerBody.CanEnter())
            next.Assign(defaultLowerBody);
    }

    // 交接并更新当前行为，再根据本帧结束时的条件审批下帧组合。
    public void Update()
    {
        if (!isActive)
            return;

        EndIfLeaving(current.Upper);
        EndIfLeaving(current.SeparateLower);
        EnterIfNew(next.Upper);
        EnterIfNew(next.SeparateLower);

        current.Upper?.Update();
        current.SeparateLower?.Update();
        if (isActive)
            next = PlanNextFrame();
    }

    // 释放离开组合的行为并执行一次结束回调。
    private void EndIfLeaving(BehaviorBase behavior)
    {
        if (behavior == null || next.Contains(behavior))
            return;

        current.Release(behavior);
        behavior.End();
    }

    // 为新增行为占用全部所需部位，再执行一次进入回调。
    private void EnterIfNew(BehaviorBase behavior)
    {
        if (behavior == null || current.Contains(behavior))
            return;

        current.Assign(behavior);
        behavior.Enter();
    }

    // 从当前组合释放自然结束者，按序审批候选，再补齐空闲的下半身。
    private BehaviorSlots PlanNextFrame()
    {
        BehaviorSlots planned = current;
        if (current.Upper?.CanExit(default) == true)
            planned.Release(current.Upper);
        if (current.SeparateLower?.CanExit(default) == true)
            planned.Release(current.SeparateLower);

        BehaviorParts reserved = 0;
        foreach (BehaviorBase candidate in candidates)
        {
            if ((reserved & candidate.Parts) != 0 || current.Contains(candidate))
                continue;
            if (TrySchedule(candidate, ref planned))
                reserved |= candidate.Parts;
        }

        if (planned.Lower == null && defaultLowerBody.CanEnter())
            planned.Assign(defaultLowerBody);
        return planned;
    }

    // 候选满足进入条件且所有仍占位的冲突者同意后，一次性修改下帧计划。
    private static bool TrySchedule(BehaviorBase candidate, ref BehaviorSlots planned)
    {
        if (!candidate.CanEnter())
            return false;

        BehaviorSlots conflicts = planned.OccupantsOf(candidate.Parts);
        var request = new BehaviorExitRequest(candidate);
        if (conflicts.Upper?.CanExit(request) == false ||
            conflicts.SeparateLower?.CanExit(request) == false)
            return false;

        planned.Release(conflicts.Upper);
        planned.Release(conflicts.SeparateLower);
        planned.Assign(candidate);
        return true;
    }

    // 丢弃待执行组合，清空槽位并各结束一次已经进入的行为。
    public void Stop()
    {
        if (!isActive)
            return;

        isActive = false;
        BehaviorSlots ending = current;
        next = default;
        current = default;
        ending.Upper?.End();
        ending.SeparateLower?.End();
    }
}
