using RPG4.Backpack.Equipment;
using UnityEngine;

// 将获准的装备操作与本帧视角、最终模型姿态和库存提交绑定到同一动作实例。
internal sealed class CharacterWeaponActions
{
    private readonly Player owner;
    private readonly CharacterEquipment equipment;
    private readonly CharacterHealth health;
    private readonly CharacterWeaponMount mount;
    private readonly CharacterPoseState pose;
    private WeaponActionState applied;
    private int frame = -1;
    private double now;
    private Ray sight;
    private CharacterInputPipeline source;

    // 执行端持有场景依赖，行为只需要动作身份和输入。
    internal CharacterWeaponActions(Player owner, CharacterEquipment equipment, CharacterHealth health,
        CharacterWeaponMount mount, CharacterPoseState pose)
    {
        this.owner = owner;
        this.equipment = equipment;
        this.health = health;
        this.mount = mount;
        this.pose = pose;
    }

    internal bool CanAim => owner.Controls.AllowsWeapon && mount && mount.SupportsAim;

    // 计划交接只核实原装备和输入，旧行为的占用限制由仲裁解决。
    internal bool IsCurrent(WeaponActionState action) =>
        action != null && owner.Controls.AllowsWeapon && equipment && equipment.isActiveAndEnabled &&
        equipment.CurrentWeapon == action;

    // 只有已获准的实际执行还要复核角色权限。
    private bool CanExecute(WeaponActionState action) => owner.AllowsWeapon && IsCurrent(action);

    // 从当前装备读取一次只读申请，尚未交付时不推进装备时钟或消费输入。
    internal WeaponOrder Describe(in CharacterInputFrame input)
    {
        if (input.WeaponInputBlocked || !equipment || !equipment.isActiveAndEnabled) return default;
        var weapon = equipment.CurrentWeapon;
        if (weapon == null) return default;
        bool canFire = CanAim && owner.HasActionPose;
        var buttons = new WeaponActionInput(canFire && input.FirePressed, canFire && input.FireHeld,
            input.ReloadPressed, input.WithdrawFire);
        var plan = weapon.Describe(Time.timeAsDouble, buttons);
        return plan.Parts == WeaponActionParts.None ? default :
            new WeaponOrder(weapon, plan, buttons, input.WantsAim);
    }

    // 只推进上一轮批准的操作，当前输入可以撤回尚未提交的请求。
    internal void Apply(in WeaponOrder order, bool withdraw)
    {
        source = null;
        if (!CanExecute(order.Weapon)) return;
        var input = order.Input;
        if (withdraw) input = new WeaponActionInput(false, false, input.ReloadPressed, true);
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
        source = pipeline;
        sight = line;
    }

    // 在动画和约束求值后消费一次本轮动作，事务回调换装时不把反馈传给新模型。
    internal void Commit()
    {
        var action = applied;
        if (frame != Time.frameCount || !CanExecute(action) ||
            !source || !source.AllowsShotCommit || !action.HasPendingShot(frame)) return;
        var observer = source;
        source = null;
        int approvedFrame = frame;
        frame = -1;
        if (!equipment.TryFire(approvedFrame, sight, health, out WeaponShot shot)) return;
        if (CanExecute(action) && mount && action.ItemId == shot.WeaponId) mount.Kick();
        var shoulder = observer && observer.isActiveAndEnabled ? observer.View.Shoulder : null;
        if (shoulder && shoulder.isActiveAndEnabled) shoulder.AddShotRecoil(shot.RecoilPitch, shot.RecoilYaw);
    }

    // 交接时同时撤销尚未消费的视角和装备操作。
    internal void Cancel(WeaponActionState ending)
    {
        applied = null;
        frame = -1;
        source = null;
        ending?.Cancel();
    }
}
