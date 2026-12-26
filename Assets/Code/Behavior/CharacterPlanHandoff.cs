// 回调可能同步停用再启用角色。旧调用即使看到输入恢复，也不能写回新一轮。
internal readonly struct FrameToken
{
    private readonly CharacterPlanHandoff owner;
    private readonly uint generation;
    internal bool IsRunning => owner != null && owner.IsRunning(generation);

    internal FrameToken(CharacterPlanHandoff owner, uint generation)
    {
        this.owner = owner;
        this.generation = generation;
    }
}

// 只交付完整帧的普通计划。首次启用或停用恢复时没有旧计划。
internal sealed class CharacterPlanHandoff
{
    private enum FramePhase { None, Running, Submitted }
    private FramePhase phase;
    private uint generation;
    private BehaviorPlan pending;

    internal FrameToken CurrentFrame => new FrameToken(this, generation);
    internal bool NeedsPlan => phase == FramePhase.Submitted;
    // 已经从生命组件取走的冲击和下一帧的一次性操作不能随实例回收而丢失。
    internal bool HasPendingAction => pending.Impact.Damage > 0f || pending.Target.Upper != null ||
        pending.Selection.HasValue || pending.Order.Weapon != null;

    // 取走计划后再执行回调，停用不会修改正在交接的局部副本。
    internal FrameToken BeginFrame(out BehaviorPlan plan)
    {
        plan = pending;
        pending = default;
        phase = FramePhase.Running;
        generation++;
        return CurrentFrame;
    }

    internal bool IsRunning(uint value) => phase == FramePhase.Running && generation == value;

    // 回调中停用或重新启用后，旧帧不能再申请下一轮判断。
    internal void MarkSubmitted(FrameToken token)
    {
        if (token.IsRunning) phase = FramePhase.Submitted;
    }

    // 判断期间若发生停用，本次结果作废。
    internal void Finish(in BehaviorPlan plan)
    {
        if (!NeedsPlan) return;
        pending = plan;
        phase = FramePhase.None;
    }

    // 同时撤销旧帧的回调权限与尚未交付的计划。
    internal void Invalidate()
    {
        phase = FramePhase.None;
        generation++;
        pending = default;
    }
}
