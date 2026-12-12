using UnityEngine;

// 仅在本轮执行期间传递实时方向、速度配置和已批准的镜头意愿。
internal readonly struct BehaviorFrame
{
    internal readonly Vector3 Direction, Facing;
    internal readonly bool Walking, AimCamera;
    internal readonly float WalkSpeed, RunSpeed;
    internal readonly AimMovementSpeeds AimSpeeds;

    // 按键边沿由计划持有，连续输入不能改变已交付的动作身份。
    internal BehaviorFrame(in CharacterInputFrame input, float walk, float run, AimMovementSpeeds aim, bool aimCamera)
    {
        Direction = input.MoveDirection;
        Facing = input.ViewForward;
        Walking = input.WantsWalk;
        WalkSpeed = walk;
        RunSpeed = run;
        AimSpeeds = aim;
        AimCamera = aimCamera;
    }
}

// 物理模块根据全身动作的进度切换碰撞姿态。
internal enum CapsuleDemand { Keep, Lower, Stand }

// 汇总已生效的运动、动作进度与观察状态，不指定片段、动画层或约束。
internal readonly struct BehaviorOutput
{
    internal readonly MotionTarget Motion;
    internal readonly BodyProgress Body;
    internal readonly CapsuleDemand Capsule;
    internal readonly bool IsAiming, UsesAimCamera;
    private readonly bool allowsFacing, allowsSpeed;

    // 下身独立决定是否开放朝向和步速覆盖，全身动作默认独占运动。
    internal BehaviorOutput(MotionTarget motion = default, BodyProgress body = default,
        CapsuleDemand capsule = CapsuleDemand.Keep, bool aiming = false, bool aimCamera = false,
        bool allowsFacing = false, bool allowsSpeed = false)
    {
        Motion = motion;
        Body = body;
        Capsule = capsule;
        IsAiming = aiming;
        UsesAimCamera = aiming && aimCamera;
        this.allowsFacing = allowsFacing;
        this.allowsSpeed = allowsSpeed;
    }

    // 主动瞄准和自动抬起共用上身姿态，镜头只跟随主动意愿。
    internal static BehaviorOutput Aim(Vector3 facing, bool camera) =>
        new BehaviorOutput(new MotionTarget(Vector3.zero, facing), aiming: true, aimCamera: camera);

    // 上身仅可覆盖获准的朝向和走跑速度，保留下身产生的位移方向与输入强度。
    internal BehaviorOutput WithUpper(in BehaviorOutput upper, in BehaviorFrame frame)
    {
        Vector3 facing = allowsFacing && upper.Motion.Facing.sqrMagnitude > 0f ? upper.Motion.Facing : Motion.Facing;
        Vector3 velocity = Motion.Velocity;
        if (allowsSpeed && upper.IsAiming && frame.AimSpeeds.TryRead(frame.Walking, out float speed))
            velocity = frame.Direction * speed;
        return new BehaviorOutput(new MotionTarget(velocity, facing), Body, Capsule, upper.IsAiming, upper.UsesAimCamera);
    }
}
