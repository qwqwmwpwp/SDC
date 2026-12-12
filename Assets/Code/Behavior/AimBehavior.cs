// 主动瞄准申请上身，实际朝向使用交接后的最新视向。
public sealed class AimBehavior : BehaviorBase
{
    private readonly CharacterWeaponActions actions;

    // 查询当前角色是否具备姿态能力。
    internal AimBehavior(CharacterWeaponActions actions) => this.actions = actions;

    // 只按本轮意愿和可用能力申请，不改变姿态进度。
    internal override BehaviorRequest Evaluate(in CharacterInputFrame input) =>
        input.WantsAim && !input.WeaponInputBlocked && actions.CanAim
            ? new BehaviorRequest(this, BehaviorParts.UpperBody) : default;

    // 进入和持续瞄准均需保留有效的输入许可与挂点。
    internal override bool IsValid(in BehaviorChanges changes) => actions.CanAim;

    // 相机与姿态读取同一份实际生效的瞄准状态。
    internal override BehaviorOutput Update(in BehaviorFrame frame) =>
        actions.CanAim ? BehaviorOutput.Aim(frame.Facing, true) : default;
}
