using UnityEngine;

// 受伤行为在取得身体部位后统一中断姿态和装备操作。
internal abstract class InjuryBehavior : BehaviorBase
{
    internal sealed override bool InterruptsPose => true;
    internal sealed override bool BlocksEquipment => true;

    // 默认独占到自然完成，死亡由角色入口统一接管。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => false;
}

// 硬直只占用上身。普通续接和停用恢复沿用原截止时间。
internal sealed class StaggerBehavior : InjuryBehavior
{
    private readonly CharacterCombatStats stats;
    private double until;

    // 使用所属角色的硬直门槛与持续时间。
    internal StaggerBehavior(CharacterCombatStats stats) => this.stats = stats;

    // 轻伤可叠加局部反应，但不延长已有的硬直。
    internal bool TriggeredBy(in InjuryImpact impact) =>
        impact.Damage > 0f && impact.Damage >= stats.staggerDamage && stats.staggerSeconds > 0f;

    // 刚好到期又受击时，同一实例也要重新进入。
    internal override BehaviorRequest Evaluate(in BehaviorInput input)
    {
        bool running = Time.timeAsDouble < until;
        return running || TriggeredBy(input.Impact)
            ? new BehaviorRequest(this, BehaviorParts.UpperBody, restart: !running) : default;
    }

    // 硬直期间只有击倒可以抢占上身。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => candidate is KnockdownBehavior;

    // 首次进入与续接使用相同的延长规则。
    internal override void Enter(in BehaviorPlan plan) => Continue(plan);

    // 实际交付时开始计时，连续受击只延长截止时间。
    internal override void Continue(in BehaviorPlan plan)
    {
        if (TriggeredBy(plan.Impact))
            until = System.Math.Max(until, Time.timeAsDouble + stats.staggerSeconds);
    }

    // 下身仍按原有输入移动。
    internal override BehaviorOutput Update(in BehaviorFrame frame) => default;

    // 仅在击倒真正接管时取消尚未结束的硬直。
    internal void Clear() => until = 0d;
}
