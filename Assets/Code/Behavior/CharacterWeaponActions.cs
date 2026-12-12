using RPG4.Backpack.Equipment;
using UnityEngine;

// 将获准的装备操作与本帧视角、最终模型姿态和库存提交绑定到同一动作实例。
internal sealed class CharacterWeaponActions
{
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
    internal CharacterWeaponActions(CharacterEquipment equipment, CharacterHealth health,
        CharacterWeaponMount mount, CharacterPoseState pose)
    {
        this.equipment = equipment;
        this.health = health;
        this.mount = mount;
        this.pose = pose;
    }

    // 每次外部调用后都可能发生换装、停用或输入撤回。
    private bool CanExecute(WeaponActionState action) =>
        action != null && health && health.AllowsWeapon && equipment && equipment.isActiveAndEnabled &&
        equipment.CurrentWeapon == action;

    // 在视角采样前执行一次获准的动作，取消回调可在执行中使本次记录失效。
    internal void Apply(WeaponActionState action, in WeaponActionInput input, in WeaponActionPlan plan)
    {
        source = null;
        if (!CanExecute(action)) return;
        applied = action;
        frame = Time.frameCount;
        now = Time.timeAsDouble;
        action.Run(now, frame, input, plan);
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
    internal void Commit(WeaponActionState action)
    {
        if (frame != Time.frameCount || action != applied || !CanExecute(action) ||
            !source || !source.AllowsShotCommit || !action.HasPendingShot(frame)) return;
        var view = source;
        source = null;
        int approvedFrame = frame;
        frame = -1;
        if (!equipment.TryFire(approvedFrame, sight, health, out WeaponShot shot)) return;
        if (CanExecute(action) && mount && action.ItemId == shot.WeaponId) mount.Kick();
        if (view && view.isActiveAndEnabled) view.ApplyShotRecoil(shot);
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
