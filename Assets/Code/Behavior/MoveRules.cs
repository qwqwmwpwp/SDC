using UnityEngine;

// 固定步按上次提交的目标和规则计算一次运动，调速参数在本步读取。
internal delegate MotionChange MotionRule(in MotionStep step, in MotionTarget target,
    float acceleration, float resistance, float turnRate);

// 同一角色的移动和制动共用固定步时钟，只有主动移动会选取转向方向。
internal sealed class MoveRules
{
    internal readonly MotionRule Drive, Brake;
    private int recentTurnSide;
    private float turnMemorySeconds;

    // 各行为只持有自己使用的计算入口，逐帧提交时复用。
    internal MoveRules()
    {
        Drive = Calculate;
        Brake = BrakeOnly;
    }

    // 角色停用时丢弃本次运行期间的方向记忆。
    internal void Reset()
    {
        recentTurnSide = 0;
        turnMemorySeconds = 0f;
    }

    // 全身动作接管后仅制动，转向记忆仍按物理时间衰减，不执行之前的移动目标。
    private MotionChange BrakeOnly(in MotionStep step, in MotionTarget target,
        float acceleration, float resistance, float turnRate)
    {
        AdvanceMemory(step.Seconds);
        return Move(step, Vector3.zero, 0f, resistance, 0f);
    }

    // 转向与位移独立推进，定向移动允许零速度时继续转身。
    private MotionChange Calculate(in MotionStep step, in MotionTarget target,
        float acceleration, float resistance, float turnRate)
    {
        AdvanceMemory(step.Seconds);
        float yaw = Turn(step.Forward, target.Facing, step.Seconds, turnRate);
        return Move(step, target.Velocity, acceleration, resistance, yaw);
    }

    // 保持先减速再加速的顺序，能站稳且没有目标时按刚体沿面实速制动。
    private static MotionChange Move(in MotionStep step, Vector3 target, float acceleration, float resistance, float yaw)
    {
        bool brakeOnGround = step.CanStand && target == Vector3.zero;
        Vector3 previous = brakeOnGround ? step.SurfaceVelocity : step.ActiveVelocity;
        // 回收落地残速的这一步只同步速度，避免重复制动。
        float brakeStep = brakeOnGround && step.Recovering ? 0f : resistance * step.Seconds;
        Vector3 velocity = Vector3.MoveTowards(previous, Vector3.zero, brakeStep);
        if (target != Vector3.zero)
            velocity = Vector3.MoveTowards(velocity, step.AlongSurface(target), acceleration * step.Seconds);
        return new MotionChange(previous, velocity, yaw);
    }

    // 每步只消费一次时间，跨行为交接保持原有的半秒有效期。
    private void AdvanceMemory(float seconds) => turnMemorySeconds = Mathf.Max(0f, turnMemorySeconds - seconds);

    // 按最新目标限速转身，仅在正后方附近用近期转向消除左右歧义。
    private float Turn(Vector3 forward, Vector3 facing, float seconds, float turnRate)
    {
        float angle = facing.sqrMagnitude > 0f ? Vector3.SignedAngle(forward, facing, Vector3.up) : 0f;
        if (Mathf.Abs(angle) >= 177f)
        {
            int side = turnMemorySeconds > 0f ? recentTurnSide : 1;
            if (Mathf.Sign(angle) != side)
                angle += side * 360f;
        }
        float yaw = Mathf.Clamp(angle / seconds, -turnRate, turnRate);
        if (Mathf.Abs(yaw) > 20f)
        {
            recentTurnSide = yaw < 0f ? -1 : 1;
            turnMemorySeconds = 0.5f;
        }
        return yaw;
    }
}
