using UnityEngine;

// 自由移动按朝向发力，定向移动允许速度方向独立于身体朝向。
public enum MovementMode { Free, Directional }

// 描述水平目标速度和朝向，零朝向表示保持当前方向。
public readonly struct MotionTarget
{
    public readonly Vector3 Velocity;
    public readonly Vector3 Facing;
    public readonly MovementMode Mode;

    // 记录一个持续到下一次行为更新的世界空间目标。
    public MotionTarget(Vector3 velocity, Vector3 facing, MovementMode mode = MovementMode.Free)
    {
        Velocity = velocity;
        Facing = facing;
        Mode = mode;
    }
}
