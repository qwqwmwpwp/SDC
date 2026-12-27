using System;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 角色战斗入口。行为持有动作进度，装备持有枪械与库存；这里统一选槽、打断和操作者的提交条件。
internal sealed class CharacterCombat
{
    private readonly Player actor;
    private readonly CharacterEquipment equipment;
    private readonly CharacterInputControl input;
    private readonly BehaviorStateMachine behaviors;
    private readonly CharacterWeaponExecution execution;
    private readonly AttackBehavior attack;
    internal int WeaponChangedFrame { get; private set; } = -1;
    internal CharacterCombatStatus Status => new CharacterCombatStatus(equipment, attack, execution.AllowsWeapon);

    internal CharacterCombat(Player actor, CharacterEquipment equipment, CharacterInputControl input,
        BehaviorStateMachine behaviors, CharacterHealth health, CharacterPoseState pose, ICharacterSync sync,
        CharacterView view)
    {
        this.actor = actor;
        this.equipment = equipment;
        this.input = input;
        this.behaviors = behaviors;
        execution = new CharacterWeaponExecution(actor, input, equipment, health, pose, sync, view);
        attack = new AttackBehavior(actor, equipment, input, execution);
    }

    // 规划器只需要候选行为，外部查询与网络操作不再取得攻击实例。
    internal BehaviorBase Attack => attack;
    internal BehaviorBase CreateAim() => new AimBehavior(execution);

    internal void Enable()
    {
        if (equipment) equipment.WeaponChanged += OnWeaponChanged;
    }

    internal void Disable()
    {
        if (equipment) equipment.WeaponChanged -= OnWeaponChanged;
        attack.Interrupt();
    }

    private void OnWeaponChanged()
    {
        WeaponChangedFrame = Time.frameCount;
        RevokeAction();
    }

    // 切枪只撤旧武器动作，保留下次选槽；开包、受控或输入源失效则撤销全部武器输入。
    internal void RevokeAction()
    {
        input.RevokeAction();
        Interrupt();
    }

    internal void CancelWeaponInput()
    {
        input.CancelWeaponInput();
        Interrupt();
    }

    private void Interrupt()
    {
        try { attack.Interrupt(); }
        finally { behaviors.ReleaseInvalid(); }
    }

    // 上轮获准的选槽在本轮采集后兑现。本轮改选立即拦截旧枪，不能把按住的扳机带给新枪。
    internal void ApplySelection(LoadoutSlotId? selection, FrameToken token)
    {
        if (!input.Active || !equipment) return;
        if (selection.HasValue && execution.AllowsWeapon && equipment.isActiveAndEnabled)
        {
            if (actor.Inventory != null) actor.Inventory.TrySelectWeapon(selection.Value);
            else if (equipment.Role != null && equipment.Role.IsActive)
                equipment.Role.TrySelectWeapon(selection.Value, out _);
        }
        if (!token.IsRunning || !equipment || equipment.Role == null) return;
        var role = equipment.Role;
        var requested = input.Frame.Selection;
        if (input.AllowsWeapon && requested.HasValue &&
            requested.Value != (role.PendingSelection ?? role.SelectedWeaponSlot)) RevokeAction();
        if (token.IsRunning && (!equipment.isActiveAndEnabled || equipment.CurrentWeapon == null || role.SelectionPending))
            input.WaitForRelease();
    }

    internal bool PrepareSight(bool presented) => execution.PrepareSight(presented);

    // 主动瞄准和直接开火都可能抵肩，切枪、换弹、撤销输入时及时收起提示。
    internal bool IsMuzzleBlocked() => (actor.UsesAimCamera || attack.IsAttacking) && !attack.Reloading &&
        !input.ActionRevoked && WeaponChangedFrame != Time.frameCount && execution.IsMuzzleBlocked();

    internal void CommitLocal(FrameToken token)
    {
        if (actor.DrivesActions && actor.CanUseWeapon) attack.CommitLocal(token);
    }

    // 主机上的远端请求没有本地镜头。校准后再查一次当前占用，同帧多发分别复核。
    private bool CanReceive()
    {
        var upper = behaviors.Current.Upper;
        return actor.IsAuthority && !actor.DrivesActions && !attack.Reloading &&
            (upper == null || upper == attack);
    }

    internal bool SubmitRemote<T>(FirearmRuntime gun, in WeaponShotOrigin origin, T path, in ReportedRound report)
        where T : struct, IShotPath =>
        CanReceive() && execution.Submit(gun, origin, path, report, false, out _, out _);

    internal bool BeginRemoteReload(FirearmRuntime gun, ulong id, Action<ItemId, ulong, bool> reply) =>
        CanReceive() && execution.AllowsAction(gun) && attack.BeginRemoteReload(gun, id, reply);

    internal void ResolveReload(ItemId weapon, ulong id, bool completed) => attack.ResolveReload(weapon, id, completed);
}
