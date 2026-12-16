using UnityEngine;

// 上身可以请求自由或定向移动，最终选择交给本轮实际占用下身的行为。
internal enum MovementMode { Free, Directional }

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
