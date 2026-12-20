using UnityEngine;

// 走跑和转弯共用一个循环，仅在首次显露时指定相位，后续由 Animator 连续播放。
internal readonly struct GaitBlend
{
    internal readonly Vector2 Direction;
    internal readonly float Run, Arc, Speed;

    internal GaitBlend(in AnimationFrame frame, CharacterAnimationSet settings, in GaitBlend previous,
        bool braking, bool crossing)
    {
        var m = frame.Motion;
        Vector2 local = new Vector2(m.SideSpeed, m.ForwardSpeed);
        float speed = frame.Speed;
        bool continuing = previous.Speed > 0f;
        Vector2 direction = local.sqrMagnitude > 0.0001f ? local.normalized :
            continuing ? previous.Direction : Vector2.up;
        float walk = settings.walk.Reference(direction);
        float run = settings.run.Reference(direction);
        float response = continuing ? 1f - Mathf.Exp(-frame.Delta / 0.055f) : 1f;

        // 反向制动尚未结束时先卸掉原方向，实速换边后再展开新步，不提前播放反向奔跑。
        Vector2 target = direction;
        if (crossing) target *= Mathf.Clamp01(speed / walk);
        // 小角度弯跑仍随实速混合，急刹时保留进动作前的跑姿，只降低蹬地频率。
        if (continuing && braking)
        {
            Direction = previous.Direction;
            Run = previous.Run;
        }
        else
        {
            Direction = continuing ? Vector2.MoveTowards(previous.Direction, target, frame.Delta * 12f) : target;
            Run = Mathf.Lerp(previous.Run, Mathf.InverseLerp(walk, run, speed), response);
        }

        float cadence = Mathf.Clamp(speed / Mathf.Lerp(walk, run, Run), 0.2f, 1.7f);
        Speed = Mathf.Lerp(previous.Speed, cadence, response);
        float yaw = frame.Free && m.CanStand && Run > 0f && !braking ? m.TurnRate : 0f;
        float shared = yaw * m.TravelTurnRate > 0f
            ? Mathf.Sign(yaw) * Mathf.Min(Mathf.Abs(yaw), Mathf.Abs(m.TravelTurnRate)) : 0f;
        float reference = shared < 0f ? settings.run.leftTurnRate : settings.run.rightTurnRate;
        float arc = Mathf.Clamp(shared / reference, -1f, 1f) * Mathf.Max(0f, Direction.y);
        Arc = Mathf.Lerp(previous.Arc, arc, response);
    }

    // 只在交接时查找最接近当前混合的标定轨迹。实际支撑强度仍读上一帧混合结果。
    internal CharacterMotion Representative
    {
        get
        {
            bool run = Run >= 0.5f;
            bool left = Direction.x < 0f;
            if (run && Mathf.Abs(Arc) >= 0.5f)
                return Arc < 0f ? CharacterMotion.RunArcLeft : CharacterMotion.RunArcRight;
            float side = Mathf.Abs(Direction.x);
            if (Direction.y < -side) return run ? CharacterMotion.RunBackward : CharacterMotion.WalkBackward;
            if (Direction.y < side * 0.4142f)
                return run ? (left ? CharacterMotion.RunLeft : CharacterMotion.RunRight)
                    : (left ? CharacterMotion.WalkLeft : CharacterMotion.WalkRight);
            if (side > Direction.y * 0.4142f)
                return run ? (left ? CharacterMotion.RunForwardLeft : CharacterMotion.RunForwardRight)
                    : (left ? CharacterMotion.WalkForwardLeft : CharacterMotion.WalkForwardRight);
            return run ? CharacterMotion.RunForward : CharacterMotion.WalkForward;
        }
    }
}
