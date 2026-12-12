using UnityEngine;

// 可选的走跑速度覆盖，空值继承基础速度，零表示明确停止。
internal readonly struct MovementOverride
{
    private readonly float? walk, run;

    // 固定上身行为本帧提供的两档速度（米每秒）。
    internal MovementOverride(float? walk, float? run)
    {
        this.walk = walk;
        this.run = run;
    }

    // 在上下身完成输出后只解析当前使用的一档速度。
    internal float Resolve(bool walking, float baseSpeed) => (walking ? walk : run) ?? baseSpeed;
}

// 位移由持有者给出，独立上身只能改写获准的朝向和地面步态。
internal readonly struct MotionDemand
{
    internal readonly Vector3 Direction, Facing;
    internal readonly float Speed;
    internal readonly bool Walking, AllowsFacing, AllowsLocomotion;

    // 方向使用世界坐标并保留输入强度，速度使用米每秒。
    internal MotionDemand(Vector3 direction, Vector3 facing, float speed = 0f, bool walking = false,
        bool allowsFacing = false, bool allowsLocomotion = false)
    {
        Direction = direction;
        Facing = facing;
        Speed = speed;
        Walking = walking;
        AllowsFacing = allowsFacing;
        AllowsLocomotion = allowsLocomotion;
    }

    // 上身未给出当前档位的速度时沿用下身原值。
    internal MotionDemand WithUpper(in MotionDemand upper, in MovementOverride speeds)
    {
        Vector3 facing = AllowsFacing && upper.Facing.sqrMagnitude > 0f ? upper.Facing : Facing;
        float speed = AllowsLocomotion ? speeds.Resolve(Walking, Speed) : Speed;
        return new MotionDemand(Direction, facing, speed, Walking);
    }
}

// 全身行为决定胶囊保持原状、卧倒或站起，物理模块统一执行。
internal enum CapsuleDemand { Keep, Lower, Stand }

// 合成运动、逻辑瞄准状态、动画和碰撞姿态，控制限制由已获准的槽位统一发布。
internal readonly struct BehaviorOutput
{
    internal readonly MotionDemand Motion;
    private readonly MovementOverride speeds;
    internal readonly AnimationDemand Animation;
    internal readonly bool IsAiming, UsesAimCamera;
    internal readonly CapsuleDemand Capsule;
    internal static BehaviorOutput Ground => new BehaviorOutput(AnimationDemand.Move);
    internal static BehaviorOutput Relaxed => new BehaviorOutput(AnimationDemand.Relaxed);

    // 自动使用瞄准姿势的动作可以独立保留普通镜头。
    internal BehaviorOutput(AnimationDemand animation, MotionDemand motion = default,
        MovementOverride speeds = default, bool aiming = false, bool aimCamera = false,
        CapsuleDemand capsule = CapsuleDemand.Keep)
    {
        Animation = animation;
        Motion = motion;
        this.speeds = speeds;
        IsAiming = aiming;
        UsesAimCamera = aiming && aimCamera;
        Capsule = capsule;
    }

    // 逻辑瞄准和表现需求来自同一决策，只有主动瞄准才请求肩视镜头。
    internal static BehaviorOutput Aim(AimParameters aim, bool aimCamera) =>
        new BehaviorOutput(AnimationDemand.Aim, new MotionDemand(Vector3.zero, aim.Facing),
            aim.Speeds, true, aimCamera);

    // 根据下身授权合并运动和基础动画，局部姿态只保留双方允许的部分。
    internal BehaviorOutput WithUpper(in BehaviorOutput upper)
    {
        BaseAnimation? mode = Motion.AllowsLocomotion ? upper.Animation.LocomotionOverride : null;
        var animation = new AnimationDemand(mode ?? Animation.Base,
            Animation.Pose & upper.Animation.Pose, Animation.Progress);
        return new BehaviorOutput(animation, Motion.WithUpper(upper.Motion, upper.speeds),
            aiming: upper.IsAiming, aimCamera: upper.UsesAimCamera, capsule: Capsule);
    }
}
