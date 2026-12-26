using UnityEngine;

// 每个控制期独立计时。Sequence 标识采样，Revision 区分纠偏前后在途的同一批操作。
// 使用公开字段供 Mirror 生成读写器。速度、朝向和瞄准方向均为世界坐标。
internal struct MotionState
{
    public uint Epoch, Sequence, Revision;
    public double Time;
    public Vector3 Position, Velocity, Target, Facing, Aim;
    public float Yaw, TurnRate, TravelTurnRate, SurfaceSpeed, Phase;
    public MovementMode Mode;
    public bool Supported, Blocked;

    // 仅供本地画面标记真实插值端点。Mirror 的运动包只传输公开字段。
    internal uint NextSequence;
    internal float Fraction;

    internal readonly MotionTarget Goal => new MotionTarget(Target, Facing, Mode);

    // 远端按实速选步态。目标变化仍可领先实速，停步和反向交给原有动画逻辑判断。
    internal readonly MotionSnapshot Observed
    {
        get
        {
            Quaternion rotation = Quaternion.Euler(0f, Yaw, 0f);
            Vector3 local = Quaternion.Inverse(rotation) * Velocity;
            return new MotionSnapshot(local.x, local.z, TurnRate, Supported, SurfaceSpeed, Blocked,
                TravelTurnRate, rotation * Vector3.forward);
        }
    }

    internal void ReadMotor(CharacterPhysics motor)
    {
        MotionSnapshot motion = motor.ReadMotion(solvedEndpoint: true);
        Position = motor.MotorPosition;
        Velocity = motor.Velocity;
        Yaw = motor.MotorYaw;
        TurnRate = motion.TurnRate;
        TravelTurnRate = motion.TravelTurnRate;
        SurfaceSpeed = motion.SurfaceSpeed;
        Supported = motion.CanStand;
        Blocked = motion.BlockedAtRest;
    }

    // 位姿按时间连续变化，目标和模式在同一采样点切换，避免急转时穿过虚构的零输入。
    internal static MotionState Blend(in MotionState from, in MotionState to, double time)
    {
        if (time >= to.Time || to.Time <= from.Time) return to;
        if (time <= from.Time) return from;
        float t = (float)((time - from.Time) / (to.Time - from.Time));
        MotionState state = from;
        state.NextSequence = to.Sequence;
        state.Fraction = t;
        state.Time = time;
        state.Position = Vector3.Lerp(from.Position, to.Position, t);
        state.Velocity = Vector3.Lerp(from.Velocity, to.Velocity, t);
        state.Yaw = Mathf.LerpAngle(from.Yaw, to.Yaw, t);
        state.TurnRate = Mathf.Lerp(from.TurnRate, to.TurnRate, t);
        state.TravelTurnRate = Mathf.Lerp(from.TravelTurnRate, to.TravelTurnRate, t);
        state.SurfaceSpeed = Mathf.Lerp(from.SurfaceSpeed, to.SurfaceSpeed, t);
        state.Phase = Mathf.Lerp(from.Phase, to.Phase, t);
        state.Aim = Vector3.Slerp(from.Aim, to.Aim, t).normalized;
        return state;
    }

    // 断流时停在已确认的位置。保留身体姿态，不让原地跑步持续下去。
    internal void Stop()
    {
        Velocity = Target = Vector3.zero;
        SurfaceSpeed = TurnRate = TravelTurnRate = 0f;
    }
}
