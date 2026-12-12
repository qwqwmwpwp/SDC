// 下身默认行为只提供移动意愿，零输入自然回到静止。
public sealed class MoveBehavior : BehaviorBase
{
    private readonly MovementParameters movement;

    internal override BehaviorParts RequiredParts => BehaviorParts.LowerBody;

    // 每个实例只读取同一角色的下身移动参数。
    internal MoveBehavior(MovementParameters movement) => this.movement = movement;

    // 所有高优先级候选处理完后尝试补齐下身。
    internal override BehaviorDecision Evaluate() =>
        new BehaviorDecision(this, RequiredParts);

    // 自由移动朝向输入方向，允许上身覆盖朝向、地面模式和速度。
    internal override BehaviorOutput Update() =>
        new BehaviorOutput(AnimationDemand.Move, new MotionDemand(movement.Direction,
            movement.Direction, movement.Speed, movement.Walking, true, true));
}
