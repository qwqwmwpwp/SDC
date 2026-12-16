// 默认下身决定实际采用的速度、朝向、运动规则与地面动画。
public sealed class MoveBehavior : BehaviorBase
{
    private readonly MotionRule drive;
    internal BehaviorRequest Default => new BehaviorRequest(this, BehaviorParts.LowerBody);

    // 登记当前角色的主动移动规则，不持有角色或刚体。
    internal MoveBehavior(MotionRule drive) => this.drive = drive;

    // 下身空闲时始终可以继续移动。
    internal override BehaviorRequest Evaluate(in BehaviorInput input) => Default;

    // 默认移动接受上身提出的方向和速度要求，位移方向和模拟输入强度始终由下身保留。
    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        var request = frame.Movement;
        float speed = request.Speed ?? (frame.Walking ? frame.WalkSpeed : frame.RunSpeed);
        var facing = request.Facing.sqrMagnitude > 0f ? request.Facing : frame.Direction;
        var target = new MotionTarget(frame.Direction * speed, facing);
        var mode = request.Mode ?? MovementMode.Free;
        var animation = mode == MovementMode.Directional
            ? BaseAnimation.DirectionalLocomotion : BaseAnimation.FreeLocomotion;
        return new BehaviorOutput(new AnimationDemand(animation), target, drive);
    }
}
