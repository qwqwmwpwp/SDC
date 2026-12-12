using System;

// 每次从真实占用重新规划，候选只在本次判断中预留部位。
internal sealed class BehaviorPlanner
{
    private readonly BehaviorBase[] candidates;
    private readonly MoveBehavior movement;

    // 终止行为优先，移动始终最后补齐下身。
    internal BehaviorPlanner(MoveBehavior movement, DeathBehavior death, params BehaviorBase[] others)
    {
        this.movement = movement;
        candidates = new BehaviorBase[others.Length + 1];
        candidates[0] = death;
        others.CopyTo(candidates, 1);
        for (int i = 0; i < candidates.Length; i++)
        {
            var candidate = candidates[i];
            if (candidate == null || Array.IndexOf(candidates, candidate) != i ||
                candidate == movement || i != 0 && candidate.IsTerminal)
                throw new ArgumentException("行为注册顺序无效或存在重复实例。");
        }
    }

    // 以真实占用重新判断，局部预留只服务本轮竞争，最终交付变化和获准参数。
    internal BehaviorChanges Decide(BehaviorSlots current, in CharacterInputFrame input, in InjuryResponse injury)
    {
        // 已结算的死亡无条件接管，旧动作即使已经失效也无需再向其查询申请。
        if (injury.Target?.IsTerminal == true)
        {
            var terminal = injury.Target.Request;
            return new BehaviorChanges(current, terminal, terminal, injury, null);
        }

        var remaining = current;
        var runningUpper = current.Upper;
        var runningLower = current.SeparateLower;
        var upperRequest = Evaluate(runningUpper, input, injury);
        var lowerRequest = Evaluate(runningLower, input, injury);
        if (upperRequest.Behavior == null) remaining.Release(runningUpper);
        if (lowerRequest.Behavior == null) remaining.Release(runningLower);

        BehaviorRequest upper = default, lower = default;
        foreach (var candidate in candidates)
        {
            var occupied = upper.Parts | lower.Parts;
            if (occupied == BehaviorParts.FullBody) break;
            var request = candidate == runningUpper ? upperRequest :
                candidate == runningLower ? lowerRequest : Evaluate(candidate, input, injury);
            if (request.Behavior == null || (occupied & request.Parts) != 0) continue;
            if (!TryReserve(ref remaining, request)) continue;
            if ((request.Parts & BehaviorParts.UpperBody) != 0) upper = request;
            if ((request.Parts & BehaviorParts.LowerBody) != 0) lower = request;
        }

        if (lower.Behavior == null) lower = runningLower == movement ? lowerRequest : movement.Default;
        return new BehaviorChanges(current, upper, lower, injury, input.WeaponInputBlocked ? null : input.Selection);
    }

    // 受击只影响本轮申请，重新判断时复用同一次结算结果。
    private static BehaviorRequest Evaluate(BehaviorBase candidate, in CharacterInputFrame input, in InjuryResponse injury)
    {
        if (candidate == null) return default;
        return candidate == injury.Target ? injury.Target.Request : candidate.Evaluate(input);
    }

    // 仅询问尚在运行的冲突者，所有部位获准后才更新本轮局部副本。
    private static bool TryReserve(ref BehaviorSlots remaining, in BehaviorRequest request)
    {
        var upper = (request.Parts & BehaviorParts.UpperBody) != 0 ? remaining.Upper : null;
        var lower = (request.Parts & BehaviorParts.LowerBody) != 0 ? remaining.Lower : null;
        var candidate = request.Behavior;
        if (!candidate.IsTerminal)
        {
            if (upper != null && upper != candidate && !upper.CanBeInterruptedBy(candidate)) return false;
            if (lower != null && lower != upper && lower != candidate && !lower.CanBeInterruptedBy(candidate))
                return false;
        }
        remaining.Release(upper);
        remaining.Release(lower);
        remaining.Release(candidate);
        return true;
    }
}
