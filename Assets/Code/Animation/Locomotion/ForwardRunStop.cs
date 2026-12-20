using System;
using UnityEngine;

// 控制器派生的单段停步时长和源动画逐帧剩余位移。
[Serializable]
public sealed class RunStopTiming
{
    public float duration, frameRate;
    public float[] remainingMeters;

    // 校验距离单调收敛到零，且片尾留有自然收势时间。
    public bool IsValid()
    {
        if (!(duration > 0f && frameRate > 0f) || remainingMeters == null || remainingMeters.Length < 2)
            return false;
        int last = remainingMeters.Length - 1;
        for (int i = 0; i < last; i++)
            if (!(remainingMeters[i] > remainingMeters[i + 1]) || float.IsInfinity(remainingMeters[i]))
                return false;
        return remainingMeters[last] == 0f && last / frameRate < duration;
    }

    // 在相邻距离采样之间插值，返回裁切片段内的秒数。
    internal float TimeAtDistance(float meters)
    {
        for (int i = 1; i < remainingMeters.Length; i++)
            if (meters >= remainingMeters[i])
                return (i - 1 + Mathf.InverseLerp(remainingMeters[i - 1], remainingMeters[i], meters)) / frameRate;
        return (remainingMeters.Length - 1) / frameRate;
    }
}

// 松键后由制动距离定位片段。收势已开始时重新输入，沿原动作过渡到真正迈出的第一步。
internal sealed class ForwardRunStop
{
    private static readonly int StopTime = Animator.StringToHash(CharacterMotionLayers.StopTime);
    private readonly RunStopTiming[] timings;
    private readonly CharacterAnimationSet settings;
    private RunStopTiming playing;
    private ActionSample sample;
    private float startDistance, stalled;
    private bool waiting, settling;
    internal bool Braking => playing != null && !settling;

    internal ForwardRunStop(RunStopTiming[] timings, CharacterAnimationSet settings)
    {
        this.timings = timings;
        this.settings = settings;
    }

    internal void Reset()
    {
        playing = null;
        waiting = settling = false;
        startDistance = stalled = 0f;
        sample = default;
    }

    internal ActionSample Update(in AnimationFrame frame, bool allowed, bool released, bool awaitingStep,
        GaitPhase phase, in MovementPose previous, AnimationPlayback playback)
    {
        bool stopped = frame.AtRest;
        bool restarting = awaitingStep && playing != null;
        if ((!allowed && !restarting) || (!stopped && !frame.Straight) || !float.IsFinite(frame.StopDistance))
        {
            waiting = false;
            playing = null;
        }
        else if (released && allowed && playing == null)
        {
            // 松键沿只有一帧。旧收势仍在退出也要登记，新动作从当前剩余距离进入。
            waiting = true;
        }

        if (waiting)
        {
            if (stopped) waiting = false;
            else if (sample.Weight <= 0.05f) Begin(frame.StopDistance, phase, previous, playback);
        }
        if (playing == null)
        {
            if (sample.Weight > 0f) sample.Release(frame.Delta, frame.Speed / settings.walk.forwardSpeed);
            return sample;
        }

        float end = (playing.remainingMeters.Length - 1) / playing.frameRate;
        if (stopped || settling)
        {
            settling = true;
            float seconds = Mathf.Max(end, sample.Time * playing.duration) + frame.Delta;
            sample.Advance(seconds / playing.duration, frame.Delta);
            // 输入可早于首个物理步。等这一小段间隙结束再把现有权重交给步态。
            if (!restarting)
                sample.Weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(end, playing.duration, seconds));
            if (seconds >= playing.duration && !restarting) Reset();
        }
        else
        {
            float next = playing.TimeAtDistance(frame.StopDistance) / playing.duration;
            stalled = next > sample.Time ? 0f : stalled + frame.Delta;
            sample.Advance(next, frame.Delta);
            float consumed = 1f - frame.StopDistance / startDistance;
            sample.Weight = Mathf.Max(sample.Weight, Mathf.SmoothStep(0f, 1f, consumed));
            // 被持续推挤时距离轨迹不再成立。
            if (stalled > 0.15f) playing = null;
        }
        return sample;
    }

    private void Begin(float distance, GaitPhase phase, in MovementPose previous, AnimationPlayback playback)
    {
        if (timings == null || distance <= 0f) { waiting = false; return; }
        var match = phase.Capture(previous, playback);
        float best = float.PositiveInfinity;
        waiting = false;
        for (int i = 0; i < Mathf.Min(timings.Length, 2); i++)
        {
            var timing = timings[i];
            var motion = i == 0 ? CharacterMotion.RunStopLeftFoot : CharacterMotion.RunStopRightFoot;
            if (timing == null || !timing.IsValid() || !playback.Available(motion)) continue;
            if (distance > timing.remainingMeters[0]) { waiting = true; continue; }
            float time = timing.TimeAtDistance(distance) / timing.duration;
            var track = settings.FootTrack(motion);
            float score = track != null ? match.Cost(track, time) : (match.Left == (i == 1) ? 0f : 1f);
            if (score >= best) continue;
            best = score;
            playing = timing;
            sample = new ActionSample(motion, StopTime, time);
        }
        if (playing == null) return;
        waiting = settling = false;
        stalled = 0f;
        startDistance = distance;
    }
}
