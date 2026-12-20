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

// 仅在自由前跑松键时启动，先等待剩余位移进入片段覆盖范围，停车后放完收势。
internal sealed class ForwardRunStop
{
    private static readonly int StopTime = Animator.StringToHash(CharacterMotionLayers.StopTime);
    private readonly RunStopTiming[] timings;
    private RunStopTiming playing;
    private CharacterMotion motion;
    private float seconds, stalled;
    private bool waiting;
    internal bool Active => waiting || playing != null;

    // 数据无效时仅停用对应脚的特殊表现。
    internal ForwardRunStop(RunStopTiming[] timings) => this.timings = timings;

    // 撤销等待状态或撤销当前制动动作。
    internal void Reset()
    {
        waiting = false;
        playing = null;
        seconds = stalled = 0f;
    }

    // 松键沿只接收一次，重新输入、失去支撑或撞墙由调度入口统一打断。
    internal AnimationPlaybackRequest? Select(in AnimationFrame frame, bool released,
        GaitPhase phase, AnimationPlayback playback)
    {
        if (released) waiting = true;
        if (waiting)
        {
            var m = frame.Motion;
            if (!frame.Straight || m.SurfaceSpeed < 0.05f || !float.IsFinite(frame.StopDistance))
            {
                Reset();
                return null;
            }
            bool left = phase.LeftSupports(playback);
            int index = left ? 1 : 0;
            var timing = timings != null && index < timings.Length ? timings[index] : null;
            motion = left ? CharacterMotion.RunStopRightFoot : CharacterMotion.RunStopLeftFoot;
            if (timing == null || !timing.IsValid() || !playback.Available(motion))
            {
                Reset();
                return null;
            }
            if (frame.StopDistance > timing.remainingMeters[0]) return null;
            playing = timing;
            waiting = false;
        }
        if (playing == null) return null;
        // 外力打断原有制动轨迹时交回普通步态，避免持续推挤导致姿势冻结。
        float sample = playing.TimeAtDistance(frame.StopDistance);
        bool stopped = frame.Motion.SurfaceSpeed < 0.05f;
        stalled = stopped || sample > seconds ? 0f : stalled + frame.Delta;
        seconds = Mathf.Max(seconds, sample);
        if (stopped) seconds += frame.Delta;
        if ((!stopped && !frame.Straight) || stalled > 0.15f || seconds >= playing.duration)
        {
            Reset();
            return null;
        }
        return new AnimationPlaybackRequest(motion, frame.Fade, timeParameter: StopTime,
            sample: seconds / playing.duration);
    }
}
