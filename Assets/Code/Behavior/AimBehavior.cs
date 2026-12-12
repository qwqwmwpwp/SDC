// 瞄准获准时主动提供姿态、视线朝向和本帧移动覆盖。
public sealed class AimBehavior : BehaviorBase
{
    private readonly AimParameters aim;

    internal override BehaviorParts RequiredParts => BehaviorParts.UpperBody;
    internal override bool RequestValid => aim.Requested;

    // 绑定本实例的瞄准意愿、方向和速度覆盖。
    internal AimBehavior(AimParameters aim) => this.aim = aim;

    // 按住时申请上身，松开时自然结束。
    internal override BehaviorDecision Evaluate() =>
        aim.Requested ? new BehaviorDecision(this, RequiredParts) : default;

    // 与其他需要相同姿态的行为使用同一份逻辑需求。
    internal override BehaviorOutput Update() =>
        aim.Available ? BehaviorOutput.Aim(aim, true) : BehaviorOutput.Relaxed;
}
