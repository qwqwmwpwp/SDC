using System;
using UnityEngine;

// 保存裁切片段内源根骨转过四分之一、二分之一和四分之三角程的归一化时刻。
[Serializable]
public struct RunTurnTiming
{
    public Vector3 angleTimes;
    public bool exitLeft;

    // 确认三个角度采样严格位于片段首尾之间。
    public bool IsValid() => angleTimes.x > 0f && angleTimes.x < angleTimes.y &&
        angleTimes.y < angleTimes.z && angleTimes.z < 1f;

    // 用中间 90° 估算稳定的旋转速率。按两侧标定斜率延伸到首尾，避免把准备和蹬离都挤进 0.5 秒。
    public float TimeAt(float fraction)
    {
        float slope = fraction < 0.5f ? angleTimes.y - angleTimes.x : angleTimes.z - angleTimes.y;
        return Mathf.Clamp01(angleTimes.y + (fraction - 0.5f) * 4f * slope);
    }
}

// 高速反向先登记制动前的速度和朝向，等第一次真实偏航确定转向侧。
internal sealed class ForwardRunTurn
{
    private static readonly int TurnTime = Animator.StringToHash(CharacterMotionLayers.TurnTime);
    private readonly RunTurnTiming[] timings;
    private readonly CharacterAnimationSet settings;
    private ActionSample sample;
    private RunTurnTiming timing;
    private Vector3 lastForward, travel;
    private float speed, side, degrees, offset, stalled, braking, push;
    internal bool Active => lastForward != Vector3.zero;
    internal bool Braking => Active && push <= 0f;

    internal ForwardRunTurn(RunTurnTiming[] timings, CharacterAnimationSet settings)
    {
        this.timings = timings;
        this.settings = settings;
    }

    internal void Reset()
    {
        lastForward = travel = Vector3.zero;
        side = degrees = offset = stalled = braking = push = speed = 0f;
        sample = default;
    }

    internal ActionSample Update(in AnimationFrame frame, bool allowed, bool running,
        GaitPhase phase, in MovementPose previous, AnimationPlayback playback)
    {
        if (Active && allowed)
        {
            // 旧片段尚可见时，保留第二次制动的起点。等它退下后按已发生的角程切入。
            if (side == 0f && sample.Weight > 0.05f)
            {
                sample.Release(frame.Delta, 1f);
                return sample;
            }
            if (Advance(frame, phase, previous, playback)) return sample;
        }
        lastForward = Vector3.zero;
        if (sample.Weight > 0f) sample.Release(frame.Delta, frame.Speed / settings.run.forwardSpeed);
        if (!allowed || !running) return sample;
        Vector3 forward = frame.Motion.Forward;
        Vector3 direction = frame.Target.Velocity.normalized;
        Vector3 velocity = frame.Velocity;
        if (Vector3.Angle(forward, direction) < 150f || Vector3.Angle(velocity, direction) < 150f)
            return sample;
        side = degrees = offset = stalled = braking = push = 0f;
        lastForward = forward;
        travel = velocity.normalized;
        speed = velocity.magnitude;
        return sample;
    }

    private bool Advance(in AnimationFrame frame, GaitPhase phase, in MovementPose previous, AnimationPlayback playback)
    {
        Vector3 forward = frame.Motion.Forward;
        float delta = Vector3.SignedAngle(lastForward, forward, Vector3.up);
        float error = Vector3.SignedAngle(forward, frame.Target.Velocity, Vector3.up);
        float remaining = Mathf.Abs(error);
        stalled = Mathf.Abs(delta) > 0.001f ? 0f : stalled + frame.Delta;
        if (stalled > 0.35f || (side != 0f && side * delta < -0.1f)) return false;
        if (side == 0f)
        {
            if (remaining < 90f) return false;
            if (Mathf.Abs(delta) < 0.1f) return true;
            side = Mathf.Sign(delta);
            if (!Begin(Mathf.Abs(delta) / 180f, phase, previous, playback)) return false;
        }
        // 允许在同侧继续修正目标。反转时退出，正后方沿用运动规则的左右容差。
        if (remaining > 2f && remaining < 177f && side * error < 0f) return false;
        lastForward = forward;
        degrees += Mathf.Max(0f, side * delta);
        float fraction = Mathf.Clamp01(degrees / 180f);
        float time = timing.TimeAt(fraction) + offset * (1f - Mathf.Clamp01(fraction * 2f));
        sample.Advance(time, frame.Delta);

        Vector3 velocity = frame.Velocity;
        float oldSpeed = Vector3.Dot(velocity, travel);
        float newSpeed = Vector3.Dot(velocity, frame.Target.Velocity.normalized);
        // 两段进度各自单调。制动权重按原方向残速建立，脚下速度过零不会切回待机。
        braking = Mathf.Max(braking, Mathf.Clamp01(1f - oldSpeed / speed));
        float aligned = Mathf.Clamp01(1f - remaining / 90f);
        float drive = Mathf.Clamp01(newSpeed / frame.Target.Velocity.magnitude);
        push = Mathf.Max(push, aligned * drive);
        sample.Weight = Mathf.SmoothStep(0f, 1f, braking) * (1f - Mathf.SmoothStep(0f, 1f, push));
        if (remaining <= 2f || degrees >= 180f)
        {
            // 转正后剩余的蹬离姿势沿当前速率淡出，步态按实际加速接管。
            lastForward = Vector3.zero;
        }
        return true;
    }

    // 同侧两段各比较标定起点附近的小窗口。入口偏移在前半转内平滑消除，不改变实际转角。
    private bool Begin(float fraction, GaitPhase phase, in MovementPose previous, AnimationPlayback playback)
    {
        if (timings == null) return false;
        var match = phase.Capture(previous, playback);
        float best = float.PositiveInfinity;
        int first = side < 0f ? 0 : 2;
        for (int i = first; i < first + 2 && i < timings.Length; i++)
        {
            var candidate = timings[i];
            var motion = CharacterMotionLayers.TurnAt(i);
            if (!candidate.IsValid() || !playback.Available(motion)) continue;
            float start = candidate.TimeAt(fraction);
            var track = settings.FootTrack(motion);
            for (int step = -2; step <= 2; step++)
            {
                float shift = step * 0.025f;
                float entry = start + shift * (1f - Mathf.Clamp01(fraction * 2f));
                if (entry < 0f || entry > 1f) continue;
                float score = track != null ? match.Cost(track, entry) : (match.Left == (i % 2 == 1) ? 0f : 1f);
                score += 0.04f * step * step;
                if (score >= best) continue;
                best = score;
                timing = candidate;
                offset = shift;
                sample = new ActionSample(motion, TurnTime, Mathf.Max(0f, candidate.TimeAt(0f) + shift));
            }
        }
        return float.IsFinite(best);
    }
}
