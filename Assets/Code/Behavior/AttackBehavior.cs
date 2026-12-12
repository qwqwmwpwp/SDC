using RPG4.Backpack.Equipment;
using UnityEngine;

// 持有本次批准的武器动作，按角色行为时序推进同一把武器。
internal sealed class AttackBehavior : BehaviorBase
{
    private readonly CharacterEquipment equipment;
    private readonly CharacterCommand command;
    private readonly AimMovementSpeeds speeds;
    private ulong speedHandle;
    private Application active;
    private bool firstUpdate;
    public override ActionIntent Animation => new ActionIntent(CharacterAction.Attack);
    public override bool UsesAimPose => active != null && (active.Plan.Kind == WeaponActionKind.Attack || command.WantsAim);
    public override Vector3 FacingOverride => UsesAimPose ? command.ViewForward : Vector3.zero;
    public override MotionTarget Motion => new MotionTarget(Vector3.zero, FacingOverride);
    internal bool HasPendingShot => active != null && active.Weapon == equipment.CurrentWeapon &&
        active.Weapon.HasPendingShot(Time.frameCount);

    // 绑定本角色的装备、输入和瞄准移动覆盖。
    internal AttackBehavior(CharacterEquipment equipment, CharacterCommand command, AimMovementSpeeds speeds)
    {
        this.equipment = equipment;
        this.command = command;
        this.speeds = speeds;
    }

    // 只读保存申请时的武器身份、版本、输入边沿、姿态和所需槽位。
    private sealed class Application : BehaviorRequest
    {
        private readonly CharacterEquipment equipment;
        private readonly ulong revision;
        private readonly int frame;
        internal readonly WeaponActionState Weapon;
        internal readonly WeaponActionInput Input;
        internal readonly WeaponActionPlan Plan;
        public override bool IsValid => equipment && equipment.CurrentWeapon == Weapon &&
            Weapon.ActionRevision == revision && Time.frameCount == unchecked(frame + 1);

        // 固定获准后下一帧才能执行的申请内容，不消耗武器或输入。
        internal Application(AttackBehavior owner, WeaponActionState weapon, WeaponActionInput input,
            WeaponActionPlan plan) : base(owner, (BehaviorParts)plan.Parts)
        {
            equipment = owner.equipment;
            Weapon = weapon;
            Input = input;
            Plan = plan;
            revision = weapon.ActionRevision;
            frame = Time.frameCount;
        }
    }

    // 从当前武器读取这次输入能申请的动作；未装备或未触发则保持空槽。
    public override BehaviorRequest Request() => Describe(false);

    // 动作类型或部位改变时重新审批；连续射击沿用已有许可。
    public override BehaviorRequest RequestReplacement() => Describe(true);

    // 以本帧输入询问武器并仅为实际的新动作建立申请。
    private Application Describe(bool replacing)
    {
        WeaponActionState state = equipment ? equipment.CurrentWeapon : null;
        if (state == null) return null;
        WeaponActionInput input = command.WeaponInput;
        WeaponActionPlan plan = state.Describe(Time.timeAsDouble, input);
        if (plan.Parts == WeaponActionParts.None) return null;
        if (replacing && active != null && active.Weapon == state &&
            active.Plan.Kind == plan.Kind && active.Plan.Parts == plan.Parts) return null;
        return new Application(this, state, input, plan);
    }

    // 运行期间由武器决定自然完成时机，另一种已申请的武器动作可以交接。
    public override bool CanExit(BehaviorExitRequest request) => request.RequestingBehavior == this ||
        active == null || active.Weapon != equipment.CurrentWeapon ||
        !active.Weapon.CanContinue(Time.timeAsDouble, command.WeaponInput);

    // 接收调度器在上一帧批准的原始快照。
    public override void Enter(BehaviorRequest approved)
    {
        active = (Application)approved;
        firstUpdate = true;
    }

    // 随当前武器姿态交接速度覆盖，并把已批准的输入交给武器。
    public override void Update()
    {
        if (active == null || equipment.CurrentWeapon != active.Weapon) return;
        if (UsesAimPose)
        {
            if (speedHandle == 0) speedHandle = speeds.Apply();
        }
        else if (speedHandle != 0)
            speeds.Release(ref speedHandle);
        WeaponActionInput input = command.WeaponInput;
        if (firstUpdate)
        {
            firstUpdate = false;
            input = new WeaponActionInput(active.Input.FirePressed || input.FirePressed, input.FireHeld,
                active.Input.ReloadPressed || input.ReloadPressed, input.WithdrawFire);
        }
        active.Weapon.Run(Time.timeAsDouble, Time.frameCount, input, active.Plan);
    }

    // 抵肩帧只向仍占用上身的原武器交付射击许可。
    internal void PrepareShoulderedShot()
    {
        if (active != null && active.Weapon == equipment.CurrentWeapon)
            active.Weapon.PrepareShoulderedShot(Time.timeAsDouble, Time.frameCount);
    }

    // 先撤回角色侧许可，再取消武器待提交效果，允许取消回调同步重入。
    public override void End()
    {
        Application ending = active;
        active = null;
        firstUpdate = false;
        speeds.Release(ref speedHandle);
        ending?.Weapon.Cancel();
    }
}
