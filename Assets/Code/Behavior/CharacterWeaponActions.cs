using RPG4.Backpack.Equipment;
using UnityEngine;

// 将获准的装备操作与本帧视角、最终模型姿态和库存提交绑定到同一动作实例。
internal sealed class CharacterWeaponActions
{
    private readonly CharacterInputControl controls;
    private readonly BehaviorStateMachine stateMachine;
    private readonly CharacterEquipment equipment;
    private readonly CharacterHealth health;
    private readonly CharacterWeaponMount mount;
    private readonly CharacterPoseState pose;
    private bool hasActionPose;
    private WeaponActionState applied;
    private int frame = -1;
    private double now;
    private Ray sight;
    private CharacterInputPipeline source;

    internal CharacterWeaponActions(CharacterInputControl controls, BehaviorStateMachine stateMachine,
        CharacterEquipment equipment, CharacterHealth health, CharacterWeaponMount mount, CharacterPoseState pose)
    {
        this.controls = controls;
        this.stateMachine = stateMachine;
        this.equipment = equipment;
        this.health = health;
        this.mount = mount;
        this.pose = pose;
    }

    // 表现绑定在本次启用期间固定，实际提交仍需确认当帧已成功呈现。
    internal void Enable(bool hasActionPose)
    {
        this.hasActionPose = hasActionPose;
        if (equipment) equipment.WeaponChanged += controls.CancelWeaponInput;
    }

    // 行为实例仍由状态机退出，避免在停用和退出时重复取消同一动作。
    internal void Disable()
    {
        if (equipment) equipment.WeaponChanged -= controls.CancelWeaponInput;
        hasActionPose = false;
        ClearPending();
    }

    internal bool CanAim => controls.AllowsWeapon && !health.IsDead && mount && mount.SupportsAim;
    private bool EquipmentAvailable => controls.AllowsWeapon && health && health.isActiveAndEnabled &&
        !stateMachine.Current.BlocksEquipment;
    internal bool AllowsWeapon => EquipmentAvailable && !health.IsDead;

    // 复核申请时上一行为可能尚未让位，仅检查输入许可及装备身份。
    internal bool IsCurrent(WeaponActionState action) =>
        action != null && controls.AllowsWeapon && equipment && equipment.isActiveAndEnabled &&
        equipment.CurrentWeapon == action;

    // 产生新操作前检查当前生命和装备，不沿用计划阶段的许可。
    private bool CanExecute(WeaponActionState action) => AllowsWeapon && IsCurrent(action);

    // 从当前装备读取一次只读申请，尚未交付时不推进装备时钟或消费输入。
    internal WeaponOrder Describe(in CharacterInputFrame input)
    {
        if (input.WeaponInputBlocked || !equipment || !equipment.isActiveAndEnabled) return default;
        var weapon = equipment.CurrentWeapon;
        if (weapon == null) return default;
        bool canFire = CanAim && hasActionPose;
        var buttons = new WeaponActionInput(canFire && input.FirePressed, canFire && input.FireHeld,
            input.ReloadPressed, input.WithdrawFire);
        var plan = weapon.Describe(Time.timeAsDouble, buttons);
        return plan.Parts == WeaponActionParts.None ? default :
            new WeaponOrder(weapon, plan, buttons, input.WantsAim);
    }

    // 采集会重置旧输入。先过滤交付后发生的撤销，再按实际占用接收操作。
    internal EquipmentPlan Prepare(in EquipmentPlan plan, in BehaviorSlots current) =>
        controls.AllowsWeapon ? plan.ForCurrent(current) : default;

    // 使用最新输入和生命状态复核选槽。换装回调可能同步撤销操作或停用角色。
    internal void ApplySelection(in EquipmentPlan plan, FrameToken token)
    {
        var selection = plan.Selection;
        if (selection.HasValue && AllowsWeapon && equipment)
            equipment.TrySelectWeapon(selection.Value, out _);
        if (!token.IsRunning) return;
        if (controls.Active && (!equipment || !equipment.isActiveAndEnabled || equipment.CurrentWeapon == null))
            controls.WaitForRelease();
    }

    // 只推进上一轮批准的操作，当前输入可以撤回尚未提交的请求。
    internal void Apply(in EquipmentPlan plan)
    {
        var order = plan.Order;
        if (order.Weapon == null) return;
        source = null;
        if (!CanExecute(order.Weapon)) return;
        var input = order.Input;
        if (controls.Frame.WithdrawFire) input = new WeaponActionInput(false, false, input.ReloadPressed, true);
        applied = order.Weapon;
        frame = Time.frameCount;
        now = Time.timeAsDouble;
        applied.Run(now, frame, input, order.Plan);
    }

    // 姿态进度决定许可，模型成功接收本帧姿态后才允许请求观察射线。
    internal bool PrepareSight(bool presented)
    {
        if (frame != Time.frameCount || !presented || !pose.IsShouldered ||
            !mount || !mount.SupportsAim || !CanExecute(applied)) return false;
        applied.PrepareShoulderedShot(now, frame);
        return applied != null && applied.HasPendingShot(frame);
    }

    // 保存提供最终有效射线的输入源，使镜头反馈和提交复核使用同一来源。
    internal void SetSight(CharacterInputPipeline pipeline, Ray line)
    {
        if (!AllowsWeapon) return;
        source = pipeline;
        sight = line;
    }

    // 有效来源只在本帧存活且准备完成时写入。同帧其他角色先提交造成的死亡
    // 不撤销这次操作，但仍要复核停用、输入撤回、换装以及实际动作身份。
    internal void Commit(FrameToken token)
    {
        var action = applied;
        if (frame != Time.frameCount || !EquipmentAvailable || !IsCurrent(action) ||
            !source || !source.AllowsShotCommit || !action.HasPendingShot(frame)) return;
        if (!token.IsRunning) return;
        var observer = source;
        source = null;
        int approvedFrame = frame;
        frame = -1;
        if (!equipment.TryFire(approvedFrame, sight, health, out WeaponShot shot)) return;
        if (!token.IsRunning) return;
        if (CanExecute(action) && mount && action.ItemId == shot.WeaponId) mount.Kick();
        var shoulder = observer && observer.isActiveAndEnabled ? observer.View.Shoulder : null;
        if (shoulder && shoulder.isActiveAndEnabled) shoulder.AddShotRecoil(shot.RecoilPitch, shot.RecoilYaw);
    }

    // 交接时同时撤销尚未消费的视角和装备操作。
    internal void Cancel(WeaponActionState ending)
    {
        ClearPending();
        ending?.Cancel();
    }

    private void ClearPending()
    {
        applied = null;
        frame = -1;
        source = null;
    }
}
