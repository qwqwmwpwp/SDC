using System;
using UnityEngine;

// 主机分别保存射手的核准轨迹和目标对外展示的轨迹。只记录复核需要的数据，不保存骨骼。
internal sealed class ShotHistory
{
    private struct Point
    {
        internal double Time, Recorded, RaiseStart;
        internal Vector3 Position, Aim;
        internal float Yaw;
        internal bool Idle;
    }

    // 同一物理步的多次采样只占一格。按 50 Hz 可覆盖 350ms 并保留插值前端。
    private readonly Point[] points = new Point[24];
    private int count, newest;
    private uint epoch, revision;

    // 新运动期不能继承旧位置。射手纠偏后也从主机给出的新基线重新开始。
    internal void Reset(in MotionState state)
    {
        // 同一次控制内纠偏不应把过快的举枪阶段变成可信起点。
        double earliest = count > 0 && state.Epoch == epoch ? points[newest].RaiseStart : double.NegativeInfinity;
        count = 0;
        epoch = state.Epoch;
        revision = state.Revision;
        Record(state);
        points[newest].RaiseStart = Math.Max(earliest, points[newest].RaiseStart);
    }

    // 合并同一物理步，保留最初的主机记录时刻。
    internal void Record(in MotionState state)
    {
        // 用连续样本限制举枪最快进度。即使每包都报满，也不能反复领取物理步误差。
        double start = state.Time - state.Phase * RifleRaiseMotion.Duration;
        double recorded = Time.unscaledTimeAsDouble;
        if (count > 0)
        {
            ref readonly var last = ref points[newest];
            start = Math.Max(start, last.RaiseStart);
            if (last.Time != state.Time)
            {
                newest = (newest + 1) % points.Length;
                if (count < points.Length) count++;
            }
            else recorded = last.Recorded; // 迟入者的出生包不能延长相同运动样本的有效期。
        }
        else count = 1;
        points[newest] = new Point
        {
            Time = state.Time, Recorded = recorded, Position = state.Position,
            Yaw = state.Yaw, Aim = state.Aim, RaiseStart = start, Idle = state.Velocity.sqrMagnitude < 0.001f
        };
    }

    // 只在真实端点之间插值。精确命中某一端点时也回看前一物理步，避免射击包自证。
    private bool Bracket(uint period, double time, out Point before, out Point after, out float t)
    {
        before = after = default;
        t = 0f;
        if (count == 0 || period != epoch || !(time >= 0d && time <= points[newest].Time)) return false;
        int index = newest;
        after = points[index];
        for (int i = 1; i < count; ++i)
        {
            index = (index + points.Length - 1) % points.Length;
            before = points[index];
            if (before.Time < time)
            {
                t = (float)((time - before.Time) / (after.Time - before.Time));
                return true;
            }
            after = before;
        }
        before = after;
        return time == after.Time;
    }

    // 射击可被后续普通运动超越。只能使用同控制期、同纠偏版本下仍能查到的核准轨迹。
    internal bool TryShooter(in MotionState shot, out Vector3 position, out float yaw,
        out Vector3 priorAim, out float elapsed)
    {
        position = priorAim = default;
        yaw = elapsed = 0f;
        if (shot.Revision != revision || !CharacterPoseState.ReachedShoulder(shot.Phase) ||
            points[newest].Time - shot.Time > MotionSync.ShotHistoryWindow ||
            !Bracket(shot.Epoch, shot.Time, out var before, out var after, out float t) ||
            before.Time == after.Time ||
            Age(before, after, t) > MotionSync.ShotHistoryWindow) return false;

        // 举枪按渲染帧推进，时间戳按物理步量化。一个固定步的余量只用于这次比较。
        double raised = shot.Time - before.RaiseStart + Time.fixedDeltaTime;
        if (raised < RifleRaiseMotion.ContactPhase * RifleRaiseMotion.Duration) return false;
        position = Vector3.Lerp(before.Position, after.Position, t);
        yaw = Mathf.LerpAngle(before.Yaw, after.Yaw, t);
        priorAim = before.Aim;
        elapsed = (float)(shot.Time - before.Time);
        return true;
    }

    // 静止后只发心跳，允许相同位置多保留一个心跳周期，但不能猜测缺失或跨期的位置。
    internal bool TryTarget(uint period, double time, double maxAge, out Vector3 position)
    {
        position = default;
        if (!Bracket(period, time, out var before, out var after, out float t)) return false;
        position = Vector3.Lerp(before.Position, after.Position, t);
        if (after.Idle && points[newest].Idle && position == points[newest].Position && position == after.Position)
            maxAge += MotionSync.IdleInterval;
        return Age(before, after, t) <= maxAge;
    }

    // 运动时间只在本角色内部可比，历史是否过期按主机实际收发时刻量取。
    private static double Age(in Point before, in Point after, float t) =>
        Time.unscaledTimeAsDouble - (before.Recorded + (after.Recorded - before.Recorded) * t);
}
