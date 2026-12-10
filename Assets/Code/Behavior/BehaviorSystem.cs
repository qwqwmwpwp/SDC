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
        FillLower(ref next);
    }

    // 交接并更新当前行为，再根据本帧结束时的条件审批下帧组合。
    public void Update()
    {
        if (!isActive)
            return;

        DiscardInvalid(next.UpperRequest);
        DiscardInvalid(next.SeparateLowerRequest);
        EndIfLeaving(current.UpperRequest);
        EndIfLeaving(current.SeparateLowerRequest);
        EnterIfNew(next.UpperRequest);
        EnterIfNew(next.SeparateLowerRequest);

        current.Upper?.Update();
        current.SeparateLower?.Update();
        if (isActive)
            next = PlanNextFrame();
    }

    // 在交接前撤回已失效的新申请，持续执行的申请由其行为管理。
    private void DiscardInvalid(BehaviorRequest request)
    {
        if (request != null && !current.Retains(request) && !request.IsValid)
            next.Release(request.Behavior);
    }

    // 释放离开组合的行为并执行一次结束回调。
    private void EndIfLeaving(BehaviorRequest request)
    {
        if (request == null || next.Retains(request))
            return;

        BehaviorBase behavior = request.Behavior;
        current.Release(behavior);
        behavior.End();
    }

    // 为新增行为占用全部所需部位，再执行一次进入回调。
    private void EnterIfNew(BehaviorRequest request)
    {
        if (!isActive || request == null || current.Retains(request))
            return;

        current.Assign(request);
        request.Behavior.Enter(request);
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
            BehaviorRequest request = current.Contains(candidate) ? candidate.RequestReplacement() : candidate.Request();
            if (request != null && (reserved & request.Parts) == 0 && TrySchedule(request, ref planned))
                reserved |= request.Parts;
        }

        FillLower(ref planned);
        return planned;
    }

    // 按原调度规则只用下半身默认行为填补空槽。
    private void FillLower(ref BehaviorSlots planned)
    {
        if (planned.Lower != null)
            return;
        BehaviorRequest request = defaultLowerBody.Request();
        if (request == null)
            return;
        if (request.Parts != BehaviorParts.LowerBody)
            throw new InvalidOperationException("默认行为必须只占用下半身。");
        planned.Assign(request);
    }

    // 候选满足进入条件且所有仍占位的冲突者同意后，一次性修改下帧计划。
    private static bool TrySchedule(BehaviorRequest application, ref BehaviorSlots planned)
    {
        BehaviorSlots conflicts = planned.OccupantsOf(application.Parts);
        var request = new BehaviorExitRequest(application.Behavior);
        if (conflicts.Upper?.CanExit(request) == false ||
            conflicts.SeparateLower?.CanExit(request) == false)
            return false;

        planned.Release(conflicts.Upper);
        planned.Release(conflicts.SeparateLower);
        planned.Release(application.Behavior);
        planned.Assign(application);
        return true;
    }

    // 立即撤销指定行为已批准的申请，并结束它当前占用的所有槽位。
    public void Cancel(BehaviorBase behavior)
    {
        next.Release(behavior);
        if (!current.Contains(behavior))
            return;
        current.Release(behavior);
        behavior.End();
    }

    // 命中在任意帧阶段立即接管所需槽位，同时撤回同部位的下一帧许可。
    internal void TakeOver(BehaviorRequest reaction)
    {
        if (!isActive) return;
        var displaced = current.OccupantsOf(reaction.Parts);
        var pending = next.OccupantsOf(reaction.Parts);
        if (pending.Upper != null) next.Release(pending.Upper);
        if (pending.SeparateLower != null) next.Release(pending.SeparateLower);
        if (displaced.Upper != null) current.Release(displaced.Upper);
        if (displaced.SeparateLower != null) current.Release(displaced.SeparateLower);

        current.Assign(reaction);
        next.Assign(reaction);
        FillLower(ref next);
        // 先发布新归属，旧行为结束回调中发生的死亡可以继续覆盖本次交接。
        if (displaced.Upper != reaction.Behavior) displaced.Upper?.End();
        if (displaced.SeparateLower != reaction.Behavior) displaced.SeparateLower?.End();
        if (!displaced.Contains(reaction.Behavior) && current.Retains(reaction))
            reaction.Behavior.Enter(reaction);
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
