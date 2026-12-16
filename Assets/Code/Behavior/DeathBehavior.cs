// 死亡永久占用全身。输入和旧行为由角色入口与状态机统一退出。
internal sealed class DeathBehavior : InjuryBehavior
{
    // 仅由生命状态触发，不参加普通行为竞争。
    internal override BehaviorRequest Evaluate(in BehaviorInput input) => default;

    internal override BehaviorOutput Update(in BehaviorFrame frame) => BehaviorOutput.Death;
}
