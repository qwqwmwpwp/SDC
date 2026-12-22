using UnityEngine;

// 每个角色独立维护掉头方向记忆，速度与时间均由固定步提供。
internal sealed class MoveRules
{
    internal const float RearAngle = 177f; // 正后方容差内沿用最近转向侧。
    private const float LateralBonus = 0.8f;

    // 自由转向可追加的侧向变化预算，实际驱动与外部校验共享同一上限。
    internal static float TurnAllowance(float limit) => limit * LateralBonus;

    private float lastTurnSign = 1f;
    private float memorySeconds;

    // 再次启用时不沿用旧的转向方向。
    internal void Reset()
    {
        lastTurnSign = 1f;
        memorySeconds = 0f;
    }

    // 旋转先决定本步能够发力的方向，已有速度只通过有限的速度增量改变。
    internal MotionChange Calculate(in MotionStep step, in MotionTarget target,
        float acceleration, float braking, float turnRate)
    {
        float seconds = step.Seconds;
        float yaw = Turn(step.Forward, target.Facing, seconds, turnRate);
        Vector3 velocity = target.Velocity;
        bool freeInput = target.Mode == MovementMode.Free && velocity != Vector3.zero;
        if (freeInput)
        {
            Vector3 facing = Quaternion.AngleAxis(yaw * seconds, Vector3.up) * step.Forward;
            float error = Vector3.SignedAngle(facing, velocity, Vector3.up);
            // 容许轻微斜向蹬地，大幅转向先减速，身体转正后恢复前进能力。
            var drive = Quaternion.AngleAxis(Mathf.Clamp(error, -12f, 12f), Vector3.up) * facing;
            velocity = drive * (velocity.magnitude * DriveFraction(Mathf.Abs(error)));
        }

        Vector3 previous = step.ActiveVelocity;
        Vector3 desired = step.SurfaceDirection(velocity) * velocity.magnitude;
        Vector3 next;
        if (!step.CanStand)
        {
            // 离地和失稳时保留惯性，只给有限的主动修正，不干涉重力。
            next = desired == Vector3.zero ? previous :
                Vector3.MoveTowards(previous, desired, acceleration * 0.2f * seconds);
        }
        else
        {
            // 直线起停沿用原加减速。只有自由换向时，才根据相对新路线的残速增加抓地力。
            bool slowing = Vector3.Dot(previous, desired - previous) < 0f;
            float limit = slowing ? braking : acceleration;
            if (freeInput && limit > 0f)
            {
                // 用输入方向衡量偏离量，实际发力仍朝身体允许的方向，避免绕过朝向限制。
                Vector3 direction = step.SurfaceDirection(target.Velocity);
                float along = Vector3.Dot(previous, direction);
                float lateral = (previous - direction * along).magnitude;
                float reverse = Mathf.Max(0f, -along);
                // 普通过弯的抓地修正仍限制在原值的 80% 以内。
                float correction = 2f * (lateral + 0.4f * reverse);
                limit += Mathf.Min(correction, TurnAllowance(limit));
                if (slowing && reverse > 0f)
                {
                    // 用速度与输入夹角的余弦平方加权，越接近正反向，制动越强。
                    // 正反向时每秒按当前反向速度的 11 倍追加制动，默认满速前冲约 0.2 米。
                    float weight = reverse * reverse / previous.sqrMagnitude;
                    limit = Mathf.Max(limit, braking + 11f * reverse * weight);
                }
            }
            float budget = limit * seconds;
            if (slowing && Vector3.Dot(previous, desired) < 0f)
                budget = Mathf.Min(budget, previous.magnitude);
            next = Vector3.MoveTowards(previous, desired, budget);
        }
        return new MotionChange(previous, next, yaw);
    }

    // 15° 内保速，120° 以外不向背后发力；余弦衰减使直行和反向边界平滑。
    private static float DriveFraction(float error)
    {
        float t = Mathf.InverseLerp(15f, 120f, error);
        return 0.5f + 0.5f * Mathf.Cos(t * Mathf.PI);
    }

    // 对固定步先减速后积分的速度序列求和，供停止动作按剩余距离采样。
    internal static float StoppingDistance(float speed, float braking, float seconds)
    {
        if (speed <= 0f) return 0f;
        if (braking <= 0f || seconds <= 0f) return float.PositiveInfinity;
        float loss = braking * seconds;
        float steps = Mathf.Floor(speed / loss);
        return Mathf.Max(0f, seconds * steps * (speed - 0.5f * loss * (steps + 1f)));
    }

    // 正后方附近优先延续最近半秒的旋转方向，消除输入微小摆动引起的左右翻转。
    private float Turn(Vector3 forward, Vector3 facing, float seconds, float turnRate)
    {
        memorySeconds = Mathf.Max(0f, memorySeconds - seconds);
        if (facing == Vector3.zero || seconds <= 0f) return 0f;
        float angle = Vector3.SignedAngle(forward, facing, Vector3.up);
        float sign = memorySeconds > 0f ? lastTurnSign : 1f;
        if (Mathf.Abs(angle) >= RearAngle && Mathf.Sign(angle) != sign)
            angle += sign * 360f;
        float rate = Mathf.Clamp(angle / seconds, -turnRate, turnRate);
        if (Mathf.Abs(rate) > 20f)
        {
            lastTurnSign = Mathf.Sign(rate);
            memorySeconds = 0.5f;
        }
        return rate;
    }
}
