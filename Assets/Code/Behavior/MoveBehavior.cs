// 默认下身在本帧直接响应移动方向和速度档位，零输入即待机。
public sealed class MoveBehavior : BehaviorBase
{
    internal BehaviorRequest Default => new BehaviorRequest(this, BehaviorParts.LowerBody);

    // 下身空闲时始终可以继续移动。
    internal override BehaviorRequest Evaluate(in CharacterInputFrame input) => Default;

    // 保留模拟输入强度，并允许上身独立改变角色朝向和速度。
    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        float speed = frame.Walking ? frame.WalkSpeed : frame.RunSpeed;
        return new BehaviorOutput(new MotionTarget(frame.Direction * speed, frame.Direction),
            allowsFacing: true, allowsSpeed: true);
    }
}
