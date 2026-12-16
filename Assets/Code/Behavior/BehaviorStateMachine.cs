// 每个角色共用一套上下身槽位。只有真正进入的行为才写入当前状态。
internal sealed class BehaviorStateMachine
{
    private readonly MoveBehavior movement;
    private BehaviorSlots current;
    private bool stopped;
    internal BehaviorSlots Current => current;
    internal bool InterruptedPose { get; private set; }

    // 默认下身只用于已交付的申请失效后补位。
    internal BehaviorStateMachine(MoveBehavior movement) => this.movement = movement;

    // 交接开始时冻结切换范围。持续行为若在复核时失效，本轮不能再尝试进入它。
    internal void ApplyPlan(in BehaviorPlan plan)
    {
        stopped = false;
        InterruptedPose = false;
        var target = plan.Target;
        var changed = current.ChangesTo(target) | plan.Restart;
        bool changeUpper = (changed & BehaviorParts.UpperBody) != 0;
        bool changeLower = (changed & BehaviorParts.LowerBody) != 0;

        var lower = current.SeparateLower;
        if (changeUpper) Exit(current.Upper);
        if (changeLower) Exit(lower);

        // 退出可能触发同步撤销，未发生行为变化的部位也要复核。
        Retain(current.Upper, plan);
        Retain(current.SeparateLower, plan);

        if (changeUpper) Enter(target.Upper, target.FullBody ? BehaviorParts.FullBody : BehaviorParts.UpperBody, plan);
        if (changeLower) Enter(target.SeparateLower, BehaviorParts.LowerBody, plan);
        if (current.Lower == null) Enter(movement, BehaviorParts.LowerBody, plan);
    }

    // 只有仍然有效的持续行为才接收新参数，全身行为只续接一次。
    private void Retain(BehaviorBase behavior, in BehaviorPlan plan)
    {
        if (stopped || behavior == null) return;
        if (!behavior.IsValid(plan)) Exit(behavior);
        else if (!stopped) behavior.Continue(plan);
    }

    // 先释放全部占用，退出回调中停用角色时不会重复结束同一实例。
    private void Exit(BehaviorBase behavior)
    {
        if (stopped || behavior == null) return;
        current.Release(behavior);
        behavior.Exit();
    }

    // 未进入的失效申请直接丢弃，全身动作一次取得两个部位。
    private void Enter(BehaviorBase behavior, BehaviorParts parts, in BehaviorPlan plan)
    {
        if (stopped || behavior == null) return;
        if (!behavior.IsValid(plan) || stopped) return;
        current.Assign(behavior, parts);
        InterruptedPose |= behavior.InterruptsPose;
        behavior.Enter(plan);
    }

    // 全身行为只推进一次。分开占用时先交付上身要求，再拼合两个部位的最终结果。
    internal BehaviorOutput Update(in BehaviorFrame frame)
    {
        var upper = current.Upper?.Update(frame) ?? default;
        if (stopped || current.FullBody || current.Lower == null) return upper;
        if (current.Upper == null) return current.Lower.Update(frame);

        var lowerFrame = new BehaviorFrame(frame, upper.Request);
        var lower = current.Lower.Update(lowerFrame);
        var animation = new AnimationDemand(lower.Animation.Base, upper.Animation.Upper, lower.Animation.Progress);
        return new BehaviorOutput(animation, lower.Motion, lower.Rule, lower.Capsule, upper.UsesAimCamera);
    }

    // 先清空占用再通知退出，防止同步停用造成重复结束。
    internal void Stop()
    {
        stopped = true;
        InterruptedPose = false;
        var ending = current;
        current = default;
        ending.Upper?.Exit();
        ending.SeparateLower?.Exit();
    }
}
