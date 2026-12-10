using UnityEngine;

// 在上半身瞄准期间提供视线朝向并持有移动速度覆盖。
public sealed class AimBehavior : FixedPartsBehavior
{
    private readonly CharacterCommand command;
    private readonly AimMovementSpeeds speeds;
    private ulong speedHandle;
    public override ActionIntent Animation => new ActionIntent(CharacterAction.Aim);
    public override Vector3 FacingOverride => command.ViewForward;
    public override bool UsesAimPose => true;

    // 绑定本角色的瞄准输入与速度覆盖入口。
    public AimBehavior(CharacterCommand command, AimMovementSpeeds speeds) : base(BehaviorParts.UpperBody)
    {
        this.command = command;
        this.speeds = speeds;
    }

    // 按住瞄准键时申请上半身。
    public override bool CanEnter() => command.WantsAim;

    // 松开瞄准键或遇到全身接管时释放上半身。
    public override bool CanExit(BehaviorExitRequest request) => request.IsInterruption || !CanEnter();

    // 获批进入上半身后立即登记本次移动覆盖。
    public override void Enter(BehaviorRequest approved) => speedHandle = speeds.Apply();

    // 朝向随本帧输入更新。
    public override void Update() { }

    // 离开槽位时自动撤回瞄准覆盖。
    public override void End() => speeds.Release(ref speedHandle);
}
