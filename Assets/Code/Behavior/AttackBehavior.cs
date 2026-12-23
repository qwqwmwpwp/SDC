using System;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using UnityEngine;

// 只保存获准动作要消费的边沿和当时的枪。换弹续接绑定到原动作，迟到回执不能重新启动它。
internal readonly struct WeaponOrder
{
    internal readonly FirearmRuntime Weapon;
    internal readonly ReloadAction Continuing;
    internal readonly ShotTrigger? Trigger;
    internal readonly bool Reload, Pressed, Held, Withdraw, AimCamera;

    // 固定这一轮获准的扳机边沿、瞄准意愿和动作身份。
    internal WeaponOrder(FirearmRuntime weapon, in CharacterInputFrame input, bool reload,
        ReloadAction continuing, ShotTrigger? trigger)
    {
        Weapon = weapon;
        Reload = reload;
        Continuing = continuing;
        Trigger = trigger;
        Pressed = input.FirePressed;
        Held = input.FireHeld;
        Withdraw = input.WithdrawFire;
        AimCamera = input.WantsAim;
    }
}

// 角色独占武器动作。远端逐发报告即时提交，持续换弹与本机共用上身槽位和阶段推进。
internal sealed class AttackBehavior : BehaviorBase
{
    private readonly Player actor;
    private readonly CharacterEquipment equipment;
    private readonly CharacterInputControl controls;
    private readonly CharacterWeaponExecution execution;
    private WeaponOrder active;
    private ReloadAction reload;
    private bool shotDuringHold;
    private double recoveryEnd;
    private (double until, ShotTrigger trigger) latePress;

    internal bool IsAttacking => active.Weapon != null && !active.Reload;
    internal bool Reloading => reload?.Running == true;
    internal float ReloadPhase => Reloading ? reload.Phase : 0f;

    // 本机和主机远端角色共用动作实例，观察者无需创建。
    internal AttackBehavior(Player actor, CharacterEquipment equipment, CharacterInputControl controls,
        CharacterWeaponExecution execution)
    {
        this.actor = actor;
        this.equipment = equipment;
        this.controls = controls;
        this.execution = execution;
    }

    // 只提出申请。自动射击可持续，点射只保留到抵肩或显式撤销。
    internal override BehaviorRequest Evaluate(in BehaviorInput input)
    {
        var gun = equipment ? equipment.CurrentWeapon : null;
        ref readonly var buttons = ref input.Controls;
        if (!execution.AllowsAction(gun) || buttons.WeaponInputBlocked) return default;
        bool loading = Reloading || buttons.ReloadPressed && ReloadAction.Available(gun, equipment.FirearmInventory);
        ShotTrigger? trigger = null;
        if (!loading)
        {
            if (!actor.DrivesActions) return default;
            bool canAim = execution.CanAim && actor.HasActionPose;
            bool held = canAim && buttons.FireHeld && gun.Item.WeaponState.Definition.FireMode == WeaponFireMode.Automatic;
            double now = Time.timeAsDouble;
            bool currentPress = canAim && buttons.FirePressed || held;
            bool request = !buttons.WithdrawFire && !execution.AwaitingShoulder && now >= gun.NextShotTime &&
                (currentPress || latePress.until > now);
            bool supplied = (request || IsAttacking && held) && equipment.FirearmInventory.CanFire(gun.ItemId);
            if (request && supplied) trigger = currentPress ? buttons.Trigger : latePress.trigger;
            bool keep = IsAttacking && (execution.AwaitingShoulder && !buttons.WithdrawFire ||
                now < recoveryEnd || held && supplied);
            if (!trigger.HasValue && !keep) return default;
        }

        bool restart = active.Weapon != gun || active.Reload != loading;
        var order = new WeaponOrder(gun, buttons, loading, Reloading ? reload : null, trigger);
        return new BehaviorRequest(this, BehaviorParts.UpperBody, restart, order);
    }

    // 伤害可能在申请后、交接前发生。已撤销的换弹续接直接丢弃。
    internal override bool IsValid(in BehaviorPlan plan) => execution.AllowsAction(plan.Order.Weapon) &&
        (plan.Order.Continuing == null || plan.Order.Continuing == reload && Reloading);
    // 装备失效或操作撤回时立即释放上身。
    internal override bool CanContinue() => execution.AllowsAction(active.Weapon);
    internal override void Enter(in BehaviorPlan plan) => active = plan.Order;
    // 续接替换输入，保留已提交阶段及收势截止时间。
    internal override void Continue(in BehaviorPlan plan) => active = plan.Order;
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => candidate is InjuryBehavior;

    // 启动和中断由行为决定，同一角色每帧只在这里推进一次换弹。
    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        var gun = active.Weapon;
        bool withdrawn = controls.Frame.WithdrawFire || active.Withdraw;
        if (active.Reload)
        {
            if (active.Continuing == null)
                reload = ReloadAction.Begin(gun, equipment.FirearmInventory, Time.timeAsDouble, execution.Requests);
            reload?.Advance(Time.timeAsDouble);
            if (withdrawn) latePress = default;
            // 本地动画播完仍在等主机时，短暂保留新按下的点射；确认前不能开火。
            else if (!actor.IsAuthority && controls.Frame.FirePressed && ReloadPhase >= 1f)
                latePress = (Time.timeAsDouble + 0.25, controls.Frame.Trigger);
        }
        else
        {
            if (!active.Held || active.Pressed) shotDuringHold = false;
            if (active.Trigger.HasValue || withdrawn) latePress = default;
            if (withdrawn) execution.ClearPending();
            else if (active.Trigger is ShotTrigger trigger) execution.Queue(gun, trigger, shotDuringHold);
        }
        return (IsAttacking || active.AimCamera) && execution.CanAim
            ? new BehaviorOutput(UpperAnimation.Aim, MovementRequest.Aim(frame), active.AimCamera) : default;
    }

    // 仅在原动作仍持有本枪时更新收势，不能把事务回调前的状态写给新武器。
    internal void CommitLocal(FrameToken token)
    {
        var gun = active.Weapon;
        if (!IsAttacking || !execution.CommitLocal(token, out double end) || !token.IsRunning ||
            !IsAttacking || active.Weapon != gun) return;
        recoveryEnd = end;
        shotDuringHold = true;
    }

    // 收到申请时即锁定枪与弹匣，后续由行为规划器续接。其间换枪、受伤或断线同样可撤回。
    internal bool BeginRemoteReload(FirearmRuntime gun, ulong id, Action<ItemId, ulong, bool> reply)
    {
        reload = ReloadAction.Begin(gun, equipment.FirearmInventory, Time.timeAsDouble, null, id, reply);
        return Reloading;
    }

    // 拒绝时一并清除依赖本次换弹的点射。
    internal void ResolveReload(ItemId weapon, ulong request, bool completed)
    {
        if (reload?.Resolve(weapon, request, completed) == true && !completed) latePress = default;
    }

    // 同步中断也覆盖尚未交给规划器的远端申请。
    internal void Interrupt()
    {
        var ending = reload;
        reload = null;
        execution.ClearPending();
        latePress = default;
        // 回执可能同步触发新的动作，旧操作的清理不能晚于通知。
        ending?.Cancel();
    }

    // 结束本次占用，保留枪械冷却和库存结果。
    internal override void Exit()
    {
        // 旧动作退出前可能已收到下一次申请，不能撤销尚未交接的新动作。
        if (actor.DrivesActions || active.Continuing == reload)
        {
            // 正常回执可能先于上轮续接抵达。保留等回执时按下的点射，仍需重新申请。
            if (Reloading) Interrupt();
            else execution.ClearPending();
            reload = null;
        }
        active = default;
        recoveryEnd = 0;
        shotDuringHold = false;
    }
}
