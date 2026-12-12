using System;

// 在角色更新开始时一次完成行为选择和交接，槽位只保存已进入的行为。
internal sealed class BehaviorSystem
{
    private readonly BehaviorBase[] candidates;
    private BehaviorSlots current;
    private bool stopped;
    internal BehaviorSlots Current => current;
    internal bool InterruptedPose { get; private set; }

    // 按优先级保存候选，首次启用和常规更新都由移动补齐空闲的下身。
    internal BehaviorSystem(MoveBehavior movement, params BehaviorBase[] candidates)
    {
        this.candidates = new BehaviorBase[candidates.Length + 1];
        candidates.CopyTo(this.candidates, 0);
        this.candidates[candidates.Length] = movement ?? throw new ArgumentNullException(nameof(movement));
        for (int i = 0; i < this.candidates.Length; i++)
        {
            var candidate = this.candidates[i];
            if (candidate == null || Array.IndexOf(this.candidates, candidate) != i)
                throw new ArgumentException("行为实例不能为空或重复注册。", nameof(candidates));
            if (i > 0 && candidate.IsTerminal)
                throw new ArgumentException("终止行为只能注册在首位。", nameof(candidates));
        }
    }

    // 当前行为先判断是否自然结束；候选循环复用这次结果，每个行为至多评估一次。
    private BehaviorPlan Plan()
    {
        BehaviorSlots remaining = current;
        var upper = current.Upper;
        var lower = current.SeparateLower;
        var upperRequest = upper?.Evaluate() ?? default;
        var lowerRequest = lower?.Evaluate() ?? default;
        if (upper != null && upperRequest.Finished) remaining.Release(upper);
        if (lower != null && lowerRequest.Finished) remaining.Release(lower);

        BehaviorPlan plan = default;
        foreach (var candidate in candidates)
        {
            if (plan.Occupied == BehaviorParts.FullBody) break;
            if ((plan.Occupied & candidate.RequiredParts) != 0) continue;

            var request = candidate == upper ? upperRequest :
                candidate == lower ? lowerRequest : candidate.Evaluate();
            if (request.Finished || (request.Parts & plan.Occupied) != 0) continue;
            if (remaining.TryReleaseFor(request)) plan.Add(request);
        }
        return plan;
    }

    // 趁输入尚未覆盖，用上轮申请和新伤情选择本轮组合，先退出再进入。
    internal void BeginFrame()
    {
        stopped = false;
        InterruptedPose = false;
        var approved = Plan();
        var oldLower = current.SeparateLower;
        Leave(current.Upper, approved);
        Leave(oldLower, approved);
        Enter(approved.Upper);
        if (approved.Lower.Behavior != approved.Upper.Behavior) Enter(approved.Lower);
    }

    // 只结束真正进入过的实例，先释放槽位以容许结束回调同步停用角色。
    private void Leave(BehaviorBase behavior, in BehaviorPlan approved)
    {
        if (stopped || behavior == null) return;
        var request = approved.Upper.Behavior == behavior ? approved.Upper : approved.Lower;
        if (request.Behavior == behavior && !request.Restart &&
            request.Parts == current.PartsOf(behavior) && behavior.RequestValid) return;
        current.Release(behavior);
        behavior.End();
    }

    // 旧行为退出时可能使装备或输入源失效，失效申请不触发生命周期。
    private void Enter(in BehaviorDecision request)
    {
        if (stopped || request.Finished || current.PartsOf(request.Behavior) != 0 ||
            !request.Behavior.RequestValid) return;
        current.Assign(request);
        InterruptedPose |= request.Behavior.InterruptsPose;
        request.Behavior.Enter(request);
    }

    // 仅推进已经交接的组合；全身行为独立输出，上下身各自执行后再合成。
    internal BehaviorOutput Execute()
    {
        BehaviorOutput top = current.Upper?.Update() ?? default;
        if (stopped) return default;
        if (current.FullBody) return top;
        BehaviorOutput bottom = current.Lower?.Update() ?? BehaviorOutput.Ground;
        return current.Upper == null ? bottom : bottom.WithUpper(top);
    }

    // 只有当前组合可以推进外部操作，全身动作使用上身入口一次。
    internal bool Apply()
    {
        if (current.Upper is IApplyBehavior upperAction) upperAction.Apply();
        if (!stopped && current.SeparateLower is IApplyBehavior lowerAction) lowerAction.Apply();
        return !stopped;
    }

    // 同步停用会清空当前组合，禁止继续提交下一个动作。
    internal void Commit()
    {
        if (current.Upper is ICommitBehavior upperAction) upperAction.Commit();
        if (!stopped && current.SeparateLower is ICommitBehavior lowerAction) lowerAction.Commit();
    }

    // 停用时只结束已经占用身体的行为，持续伤情由下次启用时重新评估。
    internal void Stop()
    {
        stopped = true;
        var ending = current;
        current = default;
        ending.Upper?.End();
        ending.SeparateLower?.End();
    }
}
