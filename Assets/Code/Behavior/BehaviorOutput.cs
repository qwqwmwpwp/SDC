using UnityEngine;

// 仅在本轮执行期间传递实时移动输入、速度配置和部位间的移动要求。
internal readonly struct BehaviorFrame
{
    internal readonly Vector3 Direction, Facing;
    internal readonly bool Walking;
    internal readonly float WalkSpeed, RunSpeed;
    internal readonly AimMovementSpeeds AimSpeeds;
    internal readonly MovementRequest Movement;

    // 按键边沿由计划持有，连续输入不能改变已交付的动作身份。
    internal BehaviorFrame(in CharacterInputFrame input, float walk, float run, AimMovementSpeeds aim)
    {
        Direction = input.MoveDirection;
        Facing = input.ViewForward;
        Walking = input.WantsWalk;
        WalkSpeed = walk;
        RunSpeed = run;
        AimSpeeds = aim;
        Movement = default;
    }

    // 在同一份实时输入上附加本帧上身的要求，只供下身执行时读取。
    internal BehaviorFrame(in BehaviorFrame source, in MovementRequest movement)
    {
        this = source;
        Movement = movement;
    }
}

// 物理模块根据全身动作的进度切换碰撞姿态。
internal enum CapsuleDemand { Keep, Lower, Stand }

// 保存单个行为或本轮组合的结果，上身的移动要求只在本轮执行期间传给下身。
internal readonly struct BehaviorOutput
{
    internal readonly MotionTarget Motion;
    internal readonly MovementRequest Request;
    internal readonly AnimationDemand Animation;
    internal readonly CapsuleDemand Capsule;
    internal readonly bool UsesAimCamera;
    internal readonly bool IsDeath;

    // 终止行为没有移动目标、碰撞姿势或动画进度。
    internal static readonly BehaviorOutput Death = new BehaviorOutput(isDeath: true);
    private BehaviorOutput(bool isDeath) : this() => IsDeath = isDeath;

    // 下身或全身提交可持续到下一轮的运动目标及全身动作进度。
    internal BehaviorOutput(AnimationDemand animation = default, MotionTarget motion = default,
        CapsuleDemand capsule = CapsuleDemand.Keep, bool usesAimCamera = false) : this()
    {
        Motion = motion;
        Request = default;
        Animation = animation;
        Capsule = capsule;
        UsesAimCamera = usesAimCamera;
    }

    // 单独占用上身时只报告上身姿态、镜头意愿及移动要求。
    internal BehaviorOutput(UpperAnimation upper, MovementRequest request, bool usesAimCamera)
        : this(new AnimationDemand(upper), usesAimCamera: usesAimCamera)
    {
        Request = request;
    }
}

// 上身姿态决定共享逻辑进度的推进方向，镜头需求单独传递。
internal enum UpperAnimation { None, Aim }

// 行为只交付上身意愿和全身动作进度，片段、混合与骨骼约束由动画系统处理。
internal readonly struct AnimationDemand
{
    internal readonly UpperAnimation Upper;
    internal readonly BodyProgress Progress;

    // 地面动作可以叠加独立上身姿态，全身动作沿用行为提供的唯一时钟。
    internal AnimationDemand(UpperAnimation upper = UpperAnimation.None,
        BodyProgress progress = default)
    {
        Upper = upper;
        Progress = progress;
    }
}

// 只传递上身提出的移动要求，零朝向和空速度表示沿用下身决定，显式零速度表示停步。
internal readonly struct MovementRequest
{
    internal readonly Vector3 Facing;
    internal readonly float? Speed;
    internal readonly MovementMode? Mode;

    // 各项要求互相独立，速度单位为米每秒。
    internal MovementRequest(Vector3 facing = default, float? speed = null, MovementMode? mode = null)
    {
        Facing = facing;
        Speed = speed;
        Mode = mode;
    }

    // 主动瞄准和自动抬起共用当前视向，只请求已配置覆盖的走跑档位。
    internal static MovementRequest Aim(in BehaviorFrame frame)
    {
        float? speed = frame.AimSpeeds.TryRead(frame.Walking, out float value) ? value : (float?)null;
        return new MovementRequest(frame.Facing, speed, MovementMode.Directional);
    }
}
