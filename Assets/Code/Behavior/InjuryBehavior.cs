// 受伤反应与普通动作共用仲裁，未获准的请求不持有控制权。
internal abstract class InjuryBehavior : BehaviorBase
{
    private readonly BehaviorParts parts;
    internal abstract bool InProgress { get; }
    internal virtual bool Requested => false;
    internal sealed override bool InterruptsPose => true;
    internal sealed override BehaviorParts RequiredParts => parts;
    internal sealed override bool BlocksEquipment => true;

    // 绑定反应需要原子占用的身体部位。
    protected InjuryBehavior(BehaviorParts parts) => this.parts = parts;

    // 只有新申请或尚未结束的反应才能占用本轮槽位。
    internal sealed override BehaviorDecision Evaluate()
    {
        bool running = InProgress;
        if (!running && !Requested) return default;
        // 起身刚结束的同一帧可能再次倒地，旧槽位仍在也要重新进入。
        return new BehaviorDecision(this, parts, !running);
    }

    // 默认持续到自然完成，终止动作由槽位统一接管。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => false;
}

// 硬直只锁定上身，倒地可接管；被拒绝的冲击不会在后续帧补触发。
internal sealed class StaggerBehavior : InjuryBehavior
{
    private double until;
    private float pendingDuration;
    internal override bool Requested => pendingDuration > 0f;
    internal override bool InProgress => UnityEngine.Time.timeAsDouble < until;

    // 硬直保留下身的移动能力。
    internal StaggerBehavior() : base(BehaviorParts.UpperBody) { }

    // 申请只保存持续秒数，等待交接的时间不计入硬直。
    internal void Request(float duration) => pendingDuration = UnityEngine.Mathf.Max(pendingDuration, duration);

    // 拒绝或撤销申请时保留已经执行过的硬直时钟。
    internal void ClearRequest() => pendingDuration = 0f;

    // 持续中的硬直只接受击倒及终止动作。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => candidate is KnockdownBehavior;

    // 首次执行及重复命中均从获准后的执行帧开始计算持续时间。
    internal override BehaviorOutput Update()
    {
        if (Requested)
        {
            until = System.Math.Max(until, UnityEngine.Time.timeAsDouble + pendingDuration);
            ClearRequest();
        }
        return BehaviorOutput.Relaxed;
    }

    // 仅在全身动作实际接管后清除硬直，临时停用保留原时钟。
    internal void Clear() => until = 0d;
}
