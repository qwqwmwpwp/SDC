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

// 保存已获准的运动与瞄准状态，普通输入限制不会抹掉动作自身的位移。
public readonly struct CharacterIntent
{
    public readonly MotionTarget Motion;
    public readonly bool IsAiming;
    public readonly bool UsesAimCamera;

    // 只解析行为的最终输出，不从动画片段反推控制状态。
    internal CharacterIntent(in BehaviorOutput output)
    {
        var demand = output.Motion;
        Motion = new MotionTarget(demand.Direction * demand.Speed, demand.Facing);
        IsAiming = output.IsAiming;
        UsesAimCamera = output.UsesAimCamera;
    }
}
