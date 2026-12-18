using RPG4.Backpack.Equipment;
using UnityEngine;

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
    private readonly CharacterEquipment equipment;
    private readonly CharacterInputControl controls;
    private readonly CharacterWeaponExecution execution;
    private WeaponOrder active;

    // 当前槽可随时变化，active 始终指向本次获准的实例。
    private WeaponActionState CurrentWeapon => equipment && equipment.isActiveAndEnabled
        ? equipment.CurrentWeapon : null;
    internal bool IsAttacking => active.Plan.Kind == WeaponActionKind.Attack;

    internal AttackBehavior(CharacterEquipment equipment, CharacterInputControl controls, CharacterWeaponExecution execution)
    {
        this.equipment = equipment;
        this.controls = controls;
        this.execution = execution;
    }

    internal override BehaviorRequest Evaluate(in BehaviorInput input)
    {
        var weapon = CurrentWeapon;
        ref readonly var buttons = ref input.Controls;
        if (weapon == null || buttons.WeaponInputBlocked) return default;

        bool canFire = execution.CanAim && execution.HasActionPose;
        var command = new WeaponActionInput(canFire && buttons.FirePressed, canFire && buttons.FireHeld,
            buttons.ReloadPressed, buttons.WithdrawFire);
        var plan = weapon.Describe(Time.timeAsDouble, command);
        if (plan.Parts == WeaponActionParts.None) return default;

        bool restart = active.Weapon != weapon || active.Plan.Kind != plan.Kind;
        return new BehaviorRequest(this, (BehaviorParts)plan.Parts, restart,
            new WeaponOrder(weapon, plan, command, buttons.WantsAim));
    }

    private bool Matches(WeaponActionState weapon) => weapon != null && weapon == CurrentWeapon;

    // 交接可能先于其他部位让位，执行时再检查实际占用与生命状态。
    internal override bool IsValid(in BehaviorPlan plan) => Matches(plan.Order.Weapon) && controls.AllowsWeapon;
    internal override bool CanContinue() => Matches(active.Weapon) && execution.AllowsWeapon;

    internal override void Enter(in BehaviorPlan plan) => active = plan.Order;
    internal override void Continue(in BehaviorPlan plan) => active = plan.Order;
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => candidate is InjuryBehavior;

    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        // 只消费已获准的按键边沿，允许最新输入明确撤回尚未执行的攻击。
        var input = active.Input;
        if (controls.Frame.WithdrawFire)
            input = new WeaponActionInput(false, false, input.ReloadPressed, true);

        // Run 可能同步触发换装或停用。先登记，退出时就能一并撤销。
        if (IsAttacking) execution.Track(active.Weapon);
        active.Weapon.Run(Time.timeAsDouble, Time.frameCount, input, active.Plan);
        return (IsAttacking || active.AimCamera) && execution.CanAim
            ? new BehaviorOutput(UpperAnimation.Aim, MovementRequest.Aim(frame), active.AimCamera) : default;
    }

    internal override void Exit()
    {
        var ending = active.Weapon;
        active = default;
        execution.ClearPending();
        ending?.Cancel();
    }
}
