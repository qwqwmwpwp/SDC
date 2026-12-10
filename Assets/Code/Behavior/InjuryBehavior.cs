// 为命中直接触发的行为保留槽位申请，普通输入仲裁不会自行启动它们。
internal abstract class InjuryBehavior : BehaviorBase
{
    internal BehaviorRequest Takeover { get; }

    // 固定本行为每次接管的身体部位。
    protected InjuryBehavior(BehaviorParts parts) => Takeover = new BehaviorRequest(this, parts);

    // 命中裁定负责启动，常规候选不重复申请。
    public sealed override BehaviorRequest Request() => null;

    // 命中数据已在当帧接管前锁定。
    public override void Enter(BehaviorRequest approved) { }

    // 默认阶段无需逐帧推进。
    public override void Update() { }

    // 保留姿势进度，停用后可在启用时恢复。
    public override void End() { }
}

// 只在有效硬直期间占用上身，移动仍使用下身行为。
internal sealed class StaggerBehavior : InjuryBehavior
{
    private double until;

    // 硬直只占用上半身。
    internal StaggerBehavior() : base(BehaviorParts.UpperBody) { }

    // 连续重受击延长恢复时间。
    internal void Extend(float duration) =>
        until = System.Math.Max(until, UnityEngine.Time.timeAsDouble + duration);

    // 到期后让下一轮普通行为重新申请武器和瞄准。
    public override bool CanExit(BehaviorExitRequest request) => UnityEngine.Time.timeAsDouble >= until;
}
