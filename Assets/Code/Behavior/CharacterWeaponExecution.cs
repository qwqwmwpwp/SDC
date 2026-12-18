using RPG4.Backpack.Equipment;
using UnityEngine;

// 将获准的装备操作与本帧视角、最终模型姿态和库存提交绑定到同一动作实例。
internal sealed class CharacterWeaponExecution
{
    private readonly CharacterInputControl controls;
    private readonly BehaviorStateMachine stateMachine;
    private readonly CharacterEquipment equipment;
    private readonly CharacterHealth health;
    private readonly CharacterWeaponMount mount;
    private readonly CharacterPoseState pose;
    private WeaponActionState applied;
    private int frame = -1;
    private Ray sight;
    private CharacterInputPipeline source;
    internal bool HasActionPose { get; private set; }

    internal CharacterWeaponExecution(CharacterInputControl controls, BehaviorStateMachine stateMachine,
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
    internal void Enable(bool hasActionPose) => HasActionPose = hasActionPose;

    // 行为实例仍由状态机退出，避免在停用和退出时重复取消同一动作。
    internal void Disable()
    {
        HasActionPose = false;
        ClearPending();
    }

    internal bool CanAim => controls.AllowsWeapon && !health.IsDead && mount && mount.SupportsAim;
    internal bool AllowsWeapon => controls.AllowsWeapon && health && health.isActiveAndEnabled &&
        !health.IsDead && !stateMachine.Current.BlocksEquipment;

    // 仅记录需要表现和帧末提交的实例。行为退出时撤销登记。
    internal void Track(WeaponActionState weapon)
    {
        applied = weapon;
        frame = Time.frameCount;
        source = null;
    }

    // 在姿态采集与最终提交处独立核对，避免使用过期模型或把旧请求交给新装备。
    private bool MatchesEquipment(WeaponActionState weapon) =>
        weapon != null && equipment && equipment.isActiveAndEnabled && equipment.CurrentWeapon == weapon;
    private bool HasCurrentAction => frame == Time.frameCount && AllowsWeapon && MatchesEquipment(applied);

    // 姿态进度决定许可，模型成功接收本帧姿态后才允许请求观察射线。
    internal bool PrepareSight(bool presented)
    {
        if (!HasCurrentAction || !presented || !pose.IsShouldered || !mount || !mount.SupportsAim) return false;
        applied.PrepareShoulderedShot(Time.timeAsDouble, frame);
        return applied != null && applied.HasPendingShot(frame);
    }

    // 保存提供最终有效射线的输入源，使镜头反馈和提交复核使用同一来源。
    internal void SetSight(CharacterInputPipeline pipeline, Ray line)
    {
        if (!HasCurrentAction) return;
        source = pipeline;
        sight = line;
    }

    // Player 在进入提交前检查死亡。此处再次核对本帧的来源、装备和动作。
    internal void Commit(FrameToken token)
    {
        if (!source || !source.AllowsShotCommit || !HasCurrentAction ||
            !applied.HasPendingShot(frame) || !token.IsRunning) return;
        var action = applied;
        var observer = source;
        int approvedFrame = frame;
        ClearPending();
        if (!equipment.TryFire(approvedFrame, sight, health, out WeaponShot shot)) return;
        if (!token.IsRunning) return;
        if (AllowsWeapon && MatchesEquipment(action) && mount && action.ItemId == shot.WeaponId) mount.Kick();
        var shoulder = observer && observer.isActiveAndEnabled ? observer.View.Shoulder : null;
        if (shoulder && shoulder.isActiveAndEnabled) shoulder.AddShotRecoil(shot.RecoilPitch, shot.RecoilYaw);
    }

    internal void ClearPending()
    {
        applied = null;
        frame = -1;
        source = null;
    }
}
