using RPG4.Backpack.Equipment;

// 记录本次获准的装备、动作与一次性操作，后续采样不能覆盖这些值。
internal readonly struct WeaponOrder
{
    internal readonly WeaponActionState Weapon;
    internal readonly WeaponActionPlan Plan;
    internal readonly WeaponActionInput Input;
    internal readonly bool AimCamera;

    // 锁定提出申请时的装备实例和主动瞄准意愿。
    internal WeaponOrder(WeaponActionState weapon, WeaponActionPlan plan, WeaponActionInput input, bool aimCamera)
    {
        Weapon = weapon;
        Plan = plan;
        Input = input;
        AimCamera = aimCamera;
    }
}

// 只维护已经进入的装备动作，未交付的申请不改变运行状态。
internal sealed class AttackBehavior : BehaviorBase
{
    private readonly CharacterWeaponActions actions;
    private WeaponActionState active;
    private WeaponActionKind kind;
    private bool aimCamera;
    internal bool IsAttacking => active != null && kind == WeaponActionKind.Attack;

    // 绑定角色装备执行端。
    internal AttackBehavior(CharacterWeaponActions actions) => this.actions = actions;

    // 只读查询动作意愿，同一件装备从攻击切换到换弹时重新进入。
    internal override BehaviorRequest Evaluate(in BehaviorInput input)
    {
        var order = actions.Describe(input.Controls);
        if (order.Weapon == null) return default;
        return new BehaviorRequest(this, (BehaviorParts)order.Plan.Parts,
            active != order.Weapon || kind != order.Plan.Kind, order);
    }

    // 持续动作也必须匹配本次交付的装备身份及当前输入许可。
    internal override bool IsValid(in BehaviorPlan plan) =>
        plan.Equipment.Owner == this && actions.IsCurrent(plan.Equipment.Order.Weapon);

    // 绑定这次实际进入的装备及动作类型。
    internal override void Enter(in BehaviorPlan plan)
    {
        var order = plan.Equipment.Order;
        active = order.Weapon;
        kind = order.Plan.Kind;
        aimCamera = order.AimCamera;
    }

    // 同一动作持续占用时也要接收本轮获准的镜头意愿，不重新进入动作。
    internal override void Continue(in BehaviorPlan plan) => aimCamera = plan.Equipment.Order.AimCamera;

    // 普通瞄准不能打断已经运行的装备动作。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => candidate is InjuryBehavior;

    // 自动抬起也请求定向移动，镜头仍只跟随获准的主动瞄准意愿。
    internal override BehaviorOutput Update(in BehaviorFrame frame) =>
        (IsAttacking || aimCamera) && actions.IsCurrent(active) && actions.CanAim
            ? new BehaviorOutput(UpperAnimation.Aim, MovementRequest.Aim(frame), aimCamera) : default;

    // 先释放身份再撤销外部操作，以防回调重入。
    internal override void Exit()
    {
        var ending = active;
        active = null;
        kind = WeaponActionKind.None;
        aimCamera = false;
        actions.Cancel(ending);
    }
}
