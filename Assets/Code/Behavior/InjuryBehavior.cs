// 受伤反应与普通动作共用仲裁，未获准的请求不持有控制权。
internal abstract class InjuryBehavior : BehaviorBase
{
    private readonly BehaviorParts parts;
    internal abstract bool InProgress { get; }
    internal BehaviorRequest Request => new BehaviorRequest(this, parts, !InProgress);
    internal sealed override bool InterruptsPose => true;
    internal sealed override bool BlocksEquipment => true;

    // 绑定反应需要原子占用的身体部位。
    protected InjuryBehavior(BehaviorParts parts) => this.parts = parts;

    // 没有新受击时，只有已经生效且仍在持续的伤情参与判断。
    internal sealed override BehaviorRequest Evaluate(in CharacterInputFrame input) =>
        InProgress ? new BehaviorRequest(this, parts) : default;

    // 默认持续到自然完成，终止动作由槽位统一接管。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => false;
}

// 硬直只锁定上身，倒地可接管；被拒绝的冲击不会在后续帧补触发。
internal sealed class StaggerBehavior : InjuryBehavior
{
    private double until;
    internal override bool InProgress => UnityEngine.Time.timeAsDouble < until;

    // 硬直保留下身的移动能力。
    internal StaggerBehavior() : base(BehaviorParts.UpperBody) { }

    // 持续中的硬直只接受击倒及终止动作。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => candidate is KnockdownBehavior;

    // 从获准执行的时刻计算硬直，重复受击只延长尚未结束的时限。
    internal void Extend(float duration) => until = System.Math.Max(until, UnityEngine.Time.timeAsDouble + duration);

    // 硬直只占用上身，计时由绝对结束时间决定。
    internal override BehaviorOutput Update(in BehaviorFrame frame) => default;

    // 仅在全身动作实际接管后清除硬直，临时停用保留原时钟。
    internal void Clear() => until = 0d;
}
