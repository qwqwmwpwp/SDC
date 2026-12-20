using UnityEngine;

// 每帧只传递混合参数，方向和速度分开过渡，速度倍率只作用于基础移动状态。
internal readonly struct GaitBlend
{
    internal readonly Vector2 Direction;
    internal readonly float Run, Arc, Speed;

    // 按实际局部速度连续混合相邻方向、走跑和弧线；低速与超出标定的速度由步频补偿。
    internal GaitBlend(in MotionSnapshot motion, CharacterAnimationSet settings, bool free,
        in GaitBlend previous, float dt)
    {
        var local = new Vector2(motion.SideSpeed, motion.ForwardSpeed);
        float horizontal = local.magnitude;
        Vector2 direction = horizontal > 0.001f ? local / horizontal : Vector2.up;
        bool continuing = previous.Speed > 0f;
        // 反向时沿直线穿过混合树中心，不强制途经左移或右移，也不在零点重新归一化。
        Direction = continuing ? Vector2.MoveTowards(previous.Direction, direction, dt * 12f) : direction;
        float speed = motion.CanStand ? motion.SurfaceSpeed : horizontal;
        float walk = settings.walk.Reference(direction);
        float run = settings.run.Reference(direction);
        float runWeight = Mathf.InverseLerp(walk, run, speed);
        float cadence = Mathf.Clamp(speed / Mathf.Lerp(walk, run, runWeight), 0.25f, 1.7f);
        // 用秒控制响应，低速起步和走跑边界的变速不再直接跟随单帧速度。
        float response = continuing ? 1f - Mathf.Exp(-dt / 0.055f) : 1f;
        Run = Mathf.Lerp(previous.Run, runWeight, response);
        Speed = Mathf.Lerp(previous.Speed, cadence, response);
        // 只有路线与身体共同转过的分量用于弧线，离开自由跑动时也按相同速率淡出。
        float rate = free && motion.CanStand && Run > 0f && Direction.y > 0f ? motion.TurnRate : 0f;
        float shared = rate * motion.TravelTurnRate > 0f
            ? Mathf.Sign(rate) * Mathf.Min(Mathf.Abs(rate), Mathf.Abs(motion.TravelTurnRate)) : 0f;
        float reference = shared < 0f ? settings.run.leftTurnRate : settings.run.rightTurnRate;
        float target = Mathf.Clamp(shared / reference, -1f, 1f) * Direction.y;
        Arc = Mathf.MoveTowards(previous.Arc, target, dt / 0.12f);
    }
}
