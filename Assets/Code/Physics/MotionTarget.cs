using UnityEngine;

// 描述水平目标速度和朝向；零朝向表示保持当前方向。
public readonly struct MotionTarget
{
    public readonly Vector3 Velocity;
    public readonly Vector3 Facing;

    // 记录一个持续到下一次行为更新的世界空间目标。
    public MotionTarget(Vector3 velocity, Vector3 facing)
    {
        Velocity = velocity;
        Facing = facing;
    }
}
