using System;

// 每次从真实占用重新规划，候选只在本次判断中预留部位。
internal sealed class BehaviorPlanner
{
    private readonly BehaviorBase[] candidates;
    private readonly MoveBehavior movement;

    // 按注册顺序审批普通行为，移动始终最后补齐下身。
    internal BehaviorPlanner(MoveBehavior movement, params BehaviorBase[] others)
    {
        this.movement = movement;
        candidates = (BehaviorBase[])others.Clone();
        for (int i = 0; i < candidates.Length; i++)
        {
            var candidate = candidates[i];
            if (candidate == null || Array.IndexOf(candidates, candidate) != i || candidate == movement)
                throw new ArgumentException("行为注册顺序无效或存在重复实例。");
        }
    }

    // 申请只在局部副本上竞争，不触发生命周期回调。
    internal BehaviorPlan Decide(BehaviorSlots current, in BehaviorInput input)
    {
        // 先释放自然结束的占用。按注册顺序竞争时复用仍在运行的行为本轮的申请。
        var remaining = current;
        var runningUpper = current.Upper;
        var runningLower = current.SeparateLower;
        var upperRequest = runningUpper?.Evaluate(input) ?? default;
        var lowerRequest = runningLower?.Evaluate(input) ?? default;
        if (upperRequest.Behavior == null) remaining.Release(runningUpper);
        if (lowerRequest.Behavior == null) remaining.Release(runningLower);

        BehaviorRequest upper = default, lower = default;
        foreach (var candidate in candidates)
        {
            var occupied = upper.Parts | lower.Parts;
            if (occupied == BehaviorParts.FullBody) break;
            var request = candidate == runningUpper ? upperRequest :
                candidate == runningLower ? lowerRequest : candidate.Evaluate(input);
            if (request.Behavior == null || (occupied & request.Parts) != 0) continue;
            if (!TryReserve(ref remaining, request)) continue;
            if ((request.Parts & BehaviorParts.UpperBody) != 0) upper = request;
            if ((request.Parts & BehaviorParts.LowerBody) != 0) lower = request;
        }

        if (lower.Behavior == null) lower = runningLower == movement ? lowerRequest : movement.Default;
        return new BehaviorPlan(upper, lower, input);
    }

    // 仅询问尚在运行的冲突者，所有部位获准后才更新本轮局部副本。
    private static bool TryReserve(ref BehaviorSlots remaining, in BehaviorRequest request)
    {
        var upper = (request.Parts & BehaviorParts.UpperBody) != 0 ? remaining.Upper : null;
        var lower = (request.Parts & BehaviorParts.LowerBody) != 0 ? remaining.Lower : null;
        var candidate = request.Behavior;
        if (upper != null && upper != candidate && !upper.CanBeInterruptedBy(candidate)) return false;
        if (lower != null && lower != upper && lower != candidate && !lower.CanBeInterruptedBy(candidate))
            return false;
        remaining.Release(upper);
        remaining.Release(lower);
        remaining.Release(candidate);
        return true;
    }
}
