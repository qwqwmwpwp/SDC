using System;
using System.Collections.Generic;
using UnityEngine;

internal enum MotionResult { Ignore, Accept, Correct }

// 拥有者和接管中的主机跑原固定步。副本把最新核准值用于校验与转发，
// 每帧只由 Sample 将插值后的位姿写到运动学刚体，主机视角同样平滑。
internal sealed class MotionSync
{
    private const double Jitter = 0.12, MaxInterval = 0.5, HandoffWindow = 0.35;
    private const float ContactMargin = 0.16f;
    private const int HistoryLength = 32;
    private readonly CharacterPhysics motor;
    private readonly MotionPath path;
    private MotionState current, airStart, handoff, sent;
    private MotionState[] history;
    private (double time, double sentAt, Vector3 position)[] sentPositions;
    private int positionCount, positionIndex;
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

    internal MotionSync(CharacterPhysics motor)
    {
        this.motor = motor;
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
        positionCount = positionIndex = 0;
        if (history != null) Array.Clear(history, 0, history.Length);
        motor.SetReplica(replica, state.Position, state.Yaw, state.Velocity, state.TurnRate, state.Supported);
    }

    internal MotionState Capture(in MotionTarget goal, Vector3 aim, float phase)
    {
        if (Replica || motor.MotorReleased) return current;
        current.Sequence++;
        current.Time = Time.fixedTimeAsDouble + clockOffset;
        current.ReadMotor(motor);
        current.Mode = goal.Mode;
        current.Target = goal.Velocity;
        current.Facing = goal.Facing;
        current.Aim = aim.normalized;
        current.Phase = phase;
        if (!MatchSession.IsServer)
        {
            history ??= new MotionState[HistoryLength];
            history[current.Sequence % HistoryLength] = current;
        }
        return current;
    }

    // 移动、转向、举枪或停止的第一帧都按正常频率发送。静止后仅保留心跳，
    // 主机对客户端角色只转发已经校验的新快照，不重复广播同一序号。
    internal bool ShouldSend(in MotionState state)
    {
        if (state.Epoch == sent.Epoch && state.Revision == sent.Revision)
        {
            if (state.Sequence == sent.Sequence) return false;
            if (state.Time - sent.Time < 0.16 && state.Velocity.sqrMagnitude < 0.001f &&
                sent.Velocity.sqrMagnitude < 0.001f && state.Position == sent.Position &&
                state.Target == sent.Target && state.Facing == sent.Facing && state.Mode == sent.Mode &&
                state.Supported == sent.Supported && state.Blocked == sent.Blocked &&
                state.Phase == sent.Phase && Mathf.Abs(Mathf.DeltaAngle(state.Yaw, sent.Yaw)) < 0.1f &&
                (state.Aim - sent.Aim).sqrMagnitude < 0.000001f) return false;
        }
        sent = state;
        return true;
    }

    private static bool Newer(uint value, uint baseline) => unchecked((int)(value - baseline)) > 0;

    // 只保留主机真正下发的位置，用于核对移动靶。即使达到 50 Hz，24 个样本也覆盖 350ms。
    internal void RecordSent(in MotionState state)
    {
        sentPositions ??= new (double, double, Vector3)[24];
        sentPositions[positionIndex] = (state.Time, Time.unscaledTimeAsDouble, state.Position);
        positionIndex = (positionIndex + 1) % sentPositions.Length;
        positionCount = Math.Min(positionCount + 1, sentPositions.Length);
    }

    internal bool TryGetSentPosition(uint epoch, double time, double maxAge, out Vector3 position)
    {
        position = default;
        if (epoch != current.Epoch || positionCount == 0 || !(time >= 0 && time <= current.Time)) return false;
        double oldest = Time.unscaledTimeAsDouble - maxAge;
        int index = (positionIndex + sentPositions.Length - 1) % sentPositions.Length;
        var later = sentPositions[index];
        if (time > later.time) return false;
        for (int i = 0; i < positionCount; ++i)
        {
            var earlier = sentPositions[index];
            if (earlier.time <= time)
            {
                double span = later.time - earlier.time;
                double t = span > 0d ? (time - earlier.time) / span : 0d;
                if (earlier.sentAt + (later.sentAt - earlier.sentAt) * t < oldest) return false;
                position = Vector3.Lerp(earlier.position, later.position, (float)t);
                return true;
            }
            later = earlier;
            index = (index + sentPositions.Length - 1) % sentPositions.Length;
        }
        return false;
    }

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

        if (!Validate(current, ref state, limits))
        {
            current.Sequence = state.Sequence;
            current.Revision++;
            state = current;
            return MotionResult.Correct;
        }
        if (upperBlocked)
        {
            state.Aim = current.Aim;
            state.Phase = 0f;
        }
        Push(state);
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
        // 帧率和丢包会改变采样间隔。只跟随正常范围内的趋势，长时间断流不扩大常态延迟。
        double gap = state.Time - current.Time;
        if (gap > 0d && gap <= 0.12) interval += (gap - interval) * 0.15;
        if (buffer.Count == 0)
        {
            sampled = Time.timeAsDouble;
            playback = current.Time - interval;
            buffer.Add(current);
        }
        if (buffer.Count == 8) buffer.RemoveAt(0);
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
            double target = MatchSession.IsServer ? interval : interval * 2;
            double rate = gap > target + interval ? 1.1 : gap < target ? 0.9 : 1d;
            playback = Math.Min(current.Time, Math.Max(current.Time - target - interval, playback + (now - sampled) * rate));
            sampled = now;
            while (buffer.Count > 1 && buffer[1].Time <= playback) buffer.RemoveAt(0);
            if (buffer.Count > 1) state = MotionState.Blend(buffer[0], buffer[1], playback);
            motor.Place(state.Position, state.Yaw);
        }
        if (now - received > Math.Max(0.2, interval * 3)) state.Stop();
        return state;
    }
}
