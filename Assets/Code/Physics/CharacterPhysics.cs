using UnityEngine;

// 保存最近物理步得到的局部水平速度和绕世界竖轴的转速。
public readonly struct MotionSnapshot
{
    public readonly float SideSpeed;
    public readonly float ForwardSpeed;
    public readonly float TurnRate;

    // 以米每秒和度每秒记录动画所需的有符号运动量。
    public MotionSnapshot(float sideSpeed, float forwardSpeed, float turnRate)
    {
        SideSpeed = sideSpeed;
        ForwardSpeed = forwardSpeed;
        TurnRate = turnRate;
    }
}

// 使用动态刚体执行水平运动目标并读取模拟结果。
public sealed class CharacterPhysics
{
    private readonly Rigidbody body;
    public MotionTarget Target { private get; set; }
    public Vector3 Forward => body.rotation * Vector3.forward;

    // 绑定竖直角色根节点上的刚体。
    public CharacterPhysics(Rigidbody body) => this.body = body;

    // 每个固定步只修正距离目标尚缺的水平速度，并限制转身幅度。
    public void Step(float seconds, float acceleration, float braking, float turnRate)
    {
        Vector3 horizontal = Vector3.ProjectOnPlane(body.velocity, Vector3.up);
        float response = Target.Velocity.sqrMagnitude < horizontal.sqrMagnitude ? braking : acceleration;
        Vector3 change = Vector3.ClampMagnitude(Target.Velocity - horizontal, response * seconds);
        body.AddForce(change, ForceMode.VelocityChange);

        float angle = Target.Facing.sqrMagnitude > 0f
            ? Vector3.SignedAngle(Forward, Target.Facing, Vector3.up) : 0f;
        float yaw = Mathf.Clamp(angle / seconds, -turnRate, turnRate) * Mathf.Deg2Rad;
        body.angularVelocity = Vector3.up * yaw;
    }

    // 从物理旋转和求解后的速度计算本地前进、侧移和实际转向。
    public MotionSnapshot ReadMotion()
    {
        Vector3 local = Quaternion.Inverse(body.rotation) * body.velocity;
        return new MotionSnapshot(local.x, local.z, body.angularVelocity.y * Mathf.Rad2Deg);
    }
}
