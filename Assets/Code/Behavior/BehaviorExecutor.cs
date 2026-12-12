// 只持有实际进入过的行为，按上轮变化完成交接和本轮推进。
internal sealed class BehaviorExecutor
{
    private readonly MoveBehavior movement;
    private BehaviorSlots current;
    private bool stopped;
    internal BehaviorSlots Current => current;
    internal bool InterruptedPose { get; private set; }

    // 默认下身只用于已交付的申请失效后补位。
    internal BehaviorExecutor(MoveBehavior movement) => this.movement = movement;

    // 先应用显式退出，再检查持续行为资格，最后接收通过复核的新增行为。
    internal void Begin(in BehaviorChanges changes)
    {
        stopped = false;
        InterruptedPose = false;
        var lower = current.SeparateLower;
        if ((changes.Exit & BehaviorParts.UpperBody) != 0) Leave(current.Upper);
        if ((changes.Exit & BehaviorParts.LowerBody) != 0) Leave(lower);

        // 退出可能触发同步撤销，未发生行为变化的部位也要复核。
        if (current.Upper != null && !current.Upper.IsValid(changes)) Leave(current.Upper);
        lower = current.SeparateLower;
        if (lower != null && !lower.IsValid(changes)) Leave(lower);

        var entering = changes.Enter;
        Accept(entering.Upper, entering.FullBody ? BehaviorParts.FullBody : BehaviorParts.UpperBody, changes);
        Accept(entering.SeparateLower, BehaviorParts.LowerBody, changes);
        if (current.Lower == null) Accept(movement, BehaviorParts.LowerBody, changes);
    }

    // 先释放全部占用，退出回调中停用角色时不会重复结束同一实例。
    private void Leave(BehaviorBase behavior)
    {
        if (stopped || behavior == null) return;
        current.Release(behavior);
        behavior.End();
    }

    // 未进入的失效申请直接丢弃，全身动作一次取得两个部位。
    private void Accept(BehaviorBase behavior, BehaviorParts parts, in BehaviorChanges changes)
    {
        if (stopped || behavior == null || !behavior.IsValid(changes)) return;
        current.Assign(behavior, parts);
        InterruptedPose |= behavior.InterruptsPose;
        behavior.Enter(changes);
    }

    // 全身行为只推进一次，上下身分开时在这里合并运动和动作状态。
    internal BehaviorOutput Execute(in BehaviorFrame frame)
    {
        var upper = current.Upper?.Update(frame) ?? default;
        if (stopped || current.FullBody) return upper;
        var lower = current.Lower?.Update(frame) ?? default;
        return current.Upper == null ? lower : lower.WithUpper(upper, frame);
    }

    // 先清空占用再通知退出，防止同步停用造成重复结束。
    internal void Stop()
    {
        stopped = true;
        var ending = current;
        current = default;
        ending.Upper?.End();
        ending.SeparateLower?.End();
    }
}
