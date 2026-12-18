// 主动瞄准申请上身，实际朝向使用交接后的最新视向。
public sealed class AimBehavior : BehaviorBase
{
    private readonly CharacterWeaponExecution execution;

    // 查询当前角色是否具备姿态能力。
    internal AimBehavior(CharacterWeaponExecution execution) => this.execution = execution;

    // 只按本轮意愿和可用能力申请，不改变姿态进度。
    internal override BehaviorRequest Evaluate(in BehaviorInput input) =>
        input.Controls.WantsAim && !input.Controls.WeaponInputBlocked && execution.CanAim
            ? new BehaviorRequest(this, BehaviorParts.UpperBody) : default;

    // 进入和持续瞄准均需保留有效的输入许可与挂点。
    internal override bool IsValid(in BehaviorPlan plan) => execution.CanAim;

    // 主动瞄准同时申请定向移动、上身姿态与瞄准镜头。
    internal override BehaviorOutput Update(in BehaviorFrame frame) =>
        execution.CanAim ? new BehaviorOutput(UpperAnimation.Aim, MovementRequest.Aim(frame), true) : default;
}
