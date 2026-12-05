using UnityEngine;

// 占用上半身并在瞄准期间提出独立的水平朝向。
public sealed class AimBehavior : BehaviorBase
{
    private readonly CharacterCommand command;
    public override ActionIntent Animation => new ActionIntent(CharacterAction.Aim);
    public override Vector3 FacingOverride => command.AimDirection;

    // 保存本角色的瞄准输入。
    public AimBehavior(CharacterCommand command) : base(BehaviorParts.UpperBody) => this.command = command;

    // 按住瞄准键时申请上半身。
    public override bool CanEnter() => command.WantsAim;

    // 松开瞄准键或遇到全身接管时释放上半身。
    public override bool CanExit(BehaviorExitRequest request) => request.IsInterruption || !CanEnter();

    // 瞄准从当前输入方向开始。
    public override void Enter() { }

    // 朝向随本帧输入更新。
    public override void Update() { }

    // 离开槽位时自动撤回瞄准覆盖。
    public override void End() { }
}
