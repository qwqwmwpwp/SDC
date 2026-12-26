using System;
using System.Collections.Generic;
using UnityEngine;

internal enum MotionResult { Ignore, Accept, Correct }

// 拥有者和接管中的主机跑原固定步。副本把最新核准值用于校验与转发，
// 客机把插值位姿写到副本，主机保持核准位置，只把插值结果交给房主的外观。
internal sealed class MotionSync
{
    internal const double ShotHistoryWindow = 0.35;
    internal const double IdleInterval = 0.16;
    internal const double ObserverDelay = 0.08;
    private const double Jitter = 0.12, MaxInterval = 0.5, HandoffWindow = 0.35;
    private const float ContactMargin = 0.16f;
    private const int HistoryLength = 32;
    private readonly CharacterPhysics motor;
    private readonly bool isServer;
    private readonly MotionPath path;
    private MotionState current, airStart, handoff, sent;
    private MotionState[] history;
    private ShotHistory approved;
    private List<MotionState> buffer;
    private double clockOffset, received, timeLeft, handoffUntil, playback, sampled, interval;
    private Vector3 correction;
    private double correctedAt;
    private float distanceLeft;
    internal MotionState Current => current;
    internal bool Replica { get; private set; }
    internal bool PendingHandoff => handoffUntil > Time.timeAsDouble && !motor.MotorReleased;
    internal void CancelHandoff() => handoffUntil = 0d;

    // 只供本机镜头跟随目标叠加。运动根节点、骨骼受击区和枪口始终使用已校正的位置。
    internal Vector3 VisualOffset
    {
        get
        {
            float t = (float)((Time.timeAsDouble - correctedAt) / 0.12);
            return correction * (1f - Mathf.SmoothStep(0f, 1f, t));
        }
    }

    internal MotionSync(CharacterPhysics motor, bool isServer)
    {
        this.motor = motor;
        this.isServer = isServer;
        path = new MotionPath(motor.Capsule);
        current.ReadMotor(motor);
        current.Aim = motor.Forward;
        clockOffset = -Time.fixedTimeAsDouble;
    }

    // 可靠交接给出共同的时间和序号起点，客户端与主机无需共享 Unity 的启动时间。
    internal void SetReplica(bool replica, in MotionState state, bool awaitHandoff = false)
    {
        if (motor.MotorReleased) return;
        handoffUntil = 0d;
        if (awaitHandoff && Replica && !replica)
        {
            handoff = current;
            handoffUntil = Time.timeAsDouble + HandoffWindow;
        }
        else
        {
            received = Time.timeAsDouble;
            timeLeft = Jitter;
            distanceLeft = ContactMargin;
            airStart = state;
        }

        Replica = replica;
        current = state;
        correction = Vector3.zero;
        interval = 0.04;
        clockOffset = state.Time - Time.fixedTimeAsDouble;
        buffer?.Clear();
        if (isServer && replica) (approved ??= new ShotHistory()).Reset(state);
        if (history != null) Array.Clear(history, 0, history.Length);
        motor.SetReplica(replica, state.Position, state.Yaw, state.Velocity, state.TurnRate, state.Supported);
    }

    internal MotionState Capture(in MotionTarget goal, Vector3 aim, float phase)
    {
        if (motor.MotorReleased) return current;
        current.Sequence++;
        current.Time = Time.fixedTimeAsDouble + clockOffset;
        current.ReadMotor(motor);
        current.Mode = goal.Mode;
        current.Target = goal.Velocity;
        current.Facing = goal.Facing;
        current.Aim = aim.normalized;
        current.Phase = phase;
        if (!isServer)
        {
            history ??= new MotionState[HistoryLength];
            history[current.Sequence % HistoryLength] = current;
        }
        return current;
    }

    // 运动、转向与姿态边沿保留原采样。仅合并静止心跳，距离限频由接收方的观察范围决定。
    internal bool ShouldSend(in MotionState state, bool changingPosture)
    {
        if (state.Epoch == sent.Epoch && state.Revision == sent.Revision)
        {
            if (state.Sequence == sent.Sequence) return false;
            if (!changingPosture && state.Time - sent.Time < IdleInterval && SameRest(sent, state)) return false;
        }
        sent = state;
        return true;
    }

    // 发包合并与静止时效共用相同的运动、转向和持枪判据。
    internal static bool SameRest(in MotionState a, in MotionState b) =>
        a.Velocity.sqrMagnitude < .001f && b.Velocity.sqrMagnitude < .001f && a.Position == b.Position &&
        a.Target == b.Target && a.Facing == b.Facing && a.Mode == b.Mode &&
        a.Supported == b.Supported && a.Blocked == b.Blocked && a.Phase == b.Phase &&
        Mathf.Abs(Mathf.DeltaAngle(a.Yaw, b.Yaw)) < .1f && (a.Aim - b.Aim).sqrMagnitude < .000001f;

    internal static bool Newer(uint value, uint baseline) => unchecked((int)(value - baseline)) > 0;

    // 回放和回查都以同一角色的运动时钟分段。大位移只识别明显跳变，留出两米容纳转向和碰撞。
    internal static bool CanBlend(double gap, bool sameRevision, Vector3 delta, float speedA, float speedB)
    {
        if (!sameRevision || !(gap >= 0d && gap <= ShotHistoryWindow)) return false;
        float travel = 2f + Mathf.Max(speedA, speedB) * (float)gap;
        return delta.sqrMagnitude <= travel * travel;
    }

    internal bool TryShooter(in MotionState shot, out Vector3 position, out float yaw,
        out Vector3 priorAim, out float elapsed) =>
        approved.TryShooter(shot, out position, out yaw, out priorAim, out elapsed);

    // 每次上传只消耗主机实际走过的时间和距离。抖动、挤压的容差不能逐包重新领取。
    private bool Validate(in MotionState from, ref MotionState state, in MotionLimits limits)
    {
        double available = Math.Min(MaxInterval, timeLeft + Time.timeAsDouble - received);
        double elapsed = state.Time - from.Time;
        if (!(elapsed >= -0.000001 && elapsed <= available + 0.000001)) return false;
        float seconds = Mathf.Max(0f, (float)elapsed);
        if (!limits.Reachable(from, state, seconds)) return false;
        Vector3 delta = state.Position - from.Position;
        float left = distanceLeft + limits.Speed * seconds - new Vector2(delta.x, delta.z).magnitude;
        if (left < 0f || !path.Clear(from.Position, state.Position)) return false;

        // 无跳跃输入。离开台阶后按最近地面处的竖直速度和重力限制最高可达位置，
        // 防止逐包小幅抬高或伪造支撑悬空。正常落地可随时结束这段下落。
        bool nearGround = path.NearGround(state.Position);
        if (!nearGround)
        {
            float air = Mathf.Max(0f, (float)(state.Time - airStart.Time));
            float ceiling = airStart.Position.y + airStart.Velocity.y * air + 0.5f * Physics.gravity.y * air * air;
            if (state.Position.y > ceiling + 0.2f) return false;
            state.Supported = false;
        }
        else airStart = state;
        if (!state.Supported)
        {
            state.SurfaceSpeed = 0f;
            state.Blocked = false;
        }

        state.Aim.Normalize();
        timeLeft = Math.Min(Jitter, Math.Max(0d, available - elapsed));
        distanceLeft = Mathf.Min(ContactMargin, left);
        received = Time.timeAsDouble;
        return true;
    }

    // 只有主机的运动副本接收拥有者上传。纠偏需可靠返回，旧版本的在途包不能触发第二轮纠偏。
    internal MotionResult ReceiveOwner(ref MotionState state, in MotionLimits limits, bool upperBlocked)
    {
        if (!Replica || motor.MotorReleased || state.Epoch != current.Epoch ||
            state.Revision != current.Revision || !Newer(state.Sequence, current.Sequence))
            return MotionResult.Ignore;

        // 浮点舍入造成的倒退也不能写入有序历史，按同一物理步核对。
        if (state.Time < current.Time && state.Time >= current.Time - 0.000001) state.Time = current.Time;
        if (!Validate(current, ref state, limits))
        {
            current.Sequence = state.Sequence;
            current.Revision++;
            buffer?.Clear();
            approved.Reset(current);
            state = current;
            return MotionResult.Correct;
        }
        if (upperBlocked)
        {
            state.Aim = current.Aim;
            state.Phase = 0f;
        }
        Push(state);
        motor.Place(state.Position, state.Yaw);
        approved.Record(state);
        return MotionResult.Accept;
    }

    // 用被拒绝的历史端点作差，逐段保留随后真正走过的合法路线。
    // 若记录已过期或新路线碰墙，只采用最后一个可达点，不把旧偏差带回主机。
    internal void Correct(in MotionState state, in MotionLimits limits)
    {
        if (Replica || motor.MotorReleased || state.Epoch != current.Epoch ||
            !Newer(state.Revision, current.Revision)) return;
        MotionState result = state;
        uint count = unchecked(current.Sequence - state.Sequence);
        if (history != null && count < HistoryLength)
        {
            MotionState sent = history[state.Sequence % HistoryLength];
            if (sent.Epoch == current.Epoch && sent.Sequence == state.Sequence && sent.Revision == current.Revision)
            {
                // 最后一段是本次回执到达前已经完成、尚未上传的物理步。
                MotionState latest = current;
                latest.ReadMotor(motor);
                latest.Time = Time.fixedTimeAsDouble + clockOffset;
                for (uint i = 1; i <= count + 1; i++)
                {
                    MotionState next = i > count ? latest : history[(state.Sequence + i) % HistoryLength];
                    MotionState moved = next;
                    double elapsed = next.Time - sent.Time;
                    moved.Position = result.Position + (next.Position - sent.Position);
                    moved.Yaw = Mathf.Repeat(result.Yaw + Mathf.DeltaAngle(sent.Yaw, next.Yaw), 360f);
                    moved.Time = result.Time + elapsed;
                    // 预留下一次发送间隔，避免过期回执产生超过主机时间上限的第二次纠偏。
                    if (!(elapsed >= 0d && moved.Time - state.Time <= MaxInterval - Jitter) ||
                        !limits.Reachable(result, moved, (float)elapsed) ||
                        !path.Clear(result.Position, moved.Position)) break;
                    result = moved;
                    sent = next;
                }
            }
        }
        result.Sequence = current.Sequence;
        result.Revision = state.Revision;
        Vector3 oldView = motor.Position + VisualOffset;
        Vector3 offset = oldView - result.Position;
        bool smooth = offset.sqrMagnitude < 0.4f * 0.4f && path.Clear(result.Position, oldView);
        SetReplica(false, result);
        if (smooth)
        {
            correction = offset;
            correctedAt = Time.timeAsDouble;
        }
    }

    // 全身接管只接受一次旧控制期的真实末帧。校验起点是接管前的最后核准位置，
    // 实际修正还需从主机已制动到的位置可达。保留主机当前速度和行为进度。
    internal bool FinishHandoff(in MotionState last, in MotionLimits limits)
    {
        if (!PendingHandoff || last.Epoch != handoff.Epoch || last.Revision != handoff.Revision ||
            !Newer(last.Sequence, handoff.Sequence)) return false;
        handoffUntil = 0d;
        MotionState end = last;
        if (!Validate(handoff, ref end, limits) || !path.Clear(motor.MotorPosition, end.Position)) return false;
        motor.CorrectPosition(end.Position);
        current.Position = end.Position;
        return true;
    }

    // 旁观者只接收当前控制期的更新。跨通道先到的新控制期由可靠交接建立基线。
    internal void Push(in MotionState state)
    {
        if (!Replica || motor.MotorReleased || state.Epoch != current.Epoch ||
            !Newer(state.Sequence, current.Sequence) || state.Time < current.Time) return;
        buffer ??= new List<MotionState>(8);
        double gap = state.Time - current.Time;
        if (!CanBlend(gap, current.Revision == state.Revision, state.Position - current.Position,
            current.Velocity.magnitude, state.Velocity.magnitude))
        {
            // 断档后从新点开始。即使下一次采样前又到了一包，也不会带回旧端点。
            buffer.Clear();
            sampled = Time.timeAsDouble;
            playback = state.Time;
            interval = 0.04;
        }
        else
        {
            // 只跟随正常采样间隔的趋势，静止心跳不拉长运动延迟。
            if (gap > 0d && gap <= 0.17 && (state.Velocity.sqrMagnitude > 0.001f ||
                current.Velocity.sqrMagnitude > 0.001f))
                interval += (gap - interval) * (gap < interval ? 0.5 : 0.15);
            if (buffer.Count == 0)
            {
                sampled = Time.timeAsDouble;
                playback = current.Time - interval;
                buffer.Add(current);
            }
            if (buffer.Count == 8) buffer.RemoveAt(0);
        }
        buffer.Add(state);
        current = state;
        received = Time.timeAsDouble;
    }

    // 主机少一段中转，缓冲可以更短。不向墙后外推，静止后的首次移动也不积压整段心跳。
    internal MotionState Sample()
    {
        MotionState state = current;
        if (!Replica || motor.MotorReleased) return state;
        double now = Time.timeAsDouble;
        if (buffer != null && buffer.Count > 0)
        {
            double gap = current.Time - playback;
            // 大间隔来自外圈限频或丢包，不应把近处的回放延迟也放大到命中历史窗以外。
            double target = isServer ? Math.Min(interval, ObserverDelay) : Math.Min(interval * 2, ObserverDelay);
            double oldest = current.Time - target - Math.Min(interval, .04);
            double rate = gap > target + interval ? 1.1 : gap < target ? 0.9 : 1d;
            playback = Math.Min(current.Time, Math.Max(oldest, playback + (now - sampled) * rate));
            sampled = now;
            while (buffer.Count > 1 && buffer[1].Time <= playback) buffer.RemoveAt(0);
            if (buffer.Count > 1) state = MotionState.Blend(buffer[0], buffer[1], playback);
            if (!isServer) motor.Place(state.Position, state.Yaw);
        }
        if (now - received > Math.Max(0.24, interval * 3)) state.Stop();
        return state;
    }
}
