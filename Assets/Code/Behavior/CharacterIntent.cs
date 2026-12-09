using UnityEngine;

// 标识可由动画资源映射的角色动作。
public enum CharacterAction { None, Ground, Aim }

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

// 描述一条播放通道上的动作及其本次启动编号。
public readonly struct ActionIntent
{
    public readonly CharacterAction Action;
    public readonly uint Sequence;

    // 持续动作默认共享编号，单次动作在实际进入时更新编号。
    public ActionIntent(CharacterAction action, uint sequence = 0)
    {
        Action = action;
        Sequence = sequence;
    }
}

// 根据已生效的上下半身占用，生成唯一运动目标和两个播放意图。
public readonly struct CharacterIntent
{
    public readonly MotionTarget Motion;
    public readonly ActionIntent Base;
    public readonly ActionIntent Upper;
    public readonly bool UsesFullBody;
    public bool IsAiming => !UsesFullBody && Upper.Action == CharacterAction.Aim;

    // 全身动作只占用基础播放通道；独立上身可以提供瞄准朝向。
    public CharacterIntent(BehaviorSlots current)
    {
        BehaviorBase lower = current.Lower;
        BehaviorBase upper = current.Upper != lower ? current.Upper : null;
        UsesFullBody = lower != null && lower == current.Upper;
        MotionTarget target = lower?.Motion ?? default;
        Vector3 aim = upper?.FacingOverride ?? Vector3.zero;
        Motion = lower != null && lower.AllowsFacingOverride && aim.sqrMagnitude > 0f
            ? new MotionTarget(target.Velocity, aim) : target;
        Base = lower?.Animation ?? new ActionIntent(CharacterAction.Ground);
        Upper = upper?.Animation ?? default;
    }
}
