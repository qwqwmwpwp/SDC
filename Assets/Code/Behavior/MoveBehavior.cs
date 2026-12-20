// 默认下身决定实际采用的速度、朝向和移动模式。
public sealed class MoveBehavior : BehaviorBase
{
    internal BehaviorRequest Default => new BehaviorRequest(this, BehaviorParts.LowerBody);

    // 下身空闲时始终可以继续移动。
    internal override BehaviorRequest Evaluate(in BehaviorInput input) => Default;

    // 默认移动接受上身提出的方向和速度要求，位移方向和模拟输入强度始终由下身保留。
    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        var request = frame.Movement;
        float speed = request.Speed ?? (frame.Walking ? frame.WalkSpeed : frame.RunSpeed);
        var facing = request.Facing.sqrMagnitude > 0f ? request.Facing : frame.Direction;
        var target = new MotionTarget(frame.Direction * speed, facing, request.Mode ?? MovementMode.Free);
        return new BehaviorOutput(motion: target);
    }
}
