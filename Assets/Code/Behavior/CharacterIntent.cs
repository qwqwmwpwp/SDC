using UnityEngine;

// 标识可由动画资源映射的角色动作。
public enum CharacterAction { None, Ground, Aim, Attack, Knockdown, Death }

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
    public readonly CharacterMotion BodyMotion;
    public readonly float Elapsed, Duration;

    // 持续动作默认共享编号，单次动作在实际进入时更新编号。
    public ActionIntent(CharacterAction action, uint sequence = 0)
    {
        Action = action;
        Sequence = sequence;
        BodyMotion = default;
        Elapsed = Duration = 0f;
    }

    // 将全身行为的片段与已用秒数交给动画层，停用恢复时可直接定位。
    internal ActionIntent(CharacterAction action, CharacterMotion motion, float elapsed, float duration)
    {
        Action = action;
        Sequence = 0;
        BodyMotion = motion;
        Duration = duration;
        Elapsed = Mathf.Clamp(elapsed, 0f, duration);
    }
}

// 根据已生效的上下半身占用，生成唯一运动目标和两个播放意图。
public readonly struct CharacterIntent
{
    public readonly MotionTarget Motion;
    public readonly ActionIntent Base;
    public readonly ActionIntent Upper;
    public readonly bool UsesFullBody;
    public readonly bool IsAiming;

    // 合并各占用者提供的运动、动作与持枪姿态，保留独立上身对移动朝向的覆盖。
    public CharacterIntent(BehaviorSlots current)
    {
        BehaviorBase lower = current.Lower;
        BehaviorBase upper = current.Upper != lower ? current.Upper : null;
        UsesFullBody = lower != null && lower == current.Upper;
        MotionTarget target = lower?.Motion ?? default;
        IsAiming = (upper?.UsesAimPose ?? false) || (lower?.UsesAimPose ?? false);
        Vector3 aim = UsesFullBody ? lower.FacingOverride : upper?.FacingOverride ?? Vector3.zero;
        Motion = lower != null && (UsesFullBody || lower.AllowsFacingOverride) && aim.sqrMagnitude > 0f
            ? new MotionTarget(target.Velocity, aim) : target;
        Base = lower?.Animation ?? new ActionIntent(CharacterAction.Ground);
        Upper = upper?.Animation ?? default;
    }
}
