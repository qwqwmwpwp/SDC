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

// 在正前跑松键后等待制动距离匹配，驱动一次停步并允许移动输入随时打断。
internal sealed class ForwardRunStop
{
    private readonly RunStopTiming[] timings; // 左脚制动、右脚制动。
    private bool hadInput, waiting;
    private RunStopTiming playing;
    private CharacterMotion variant;
    private float seconds;
    internal float NormalizedTime => playing == null ? 0f : seconds / playing.duration;

    // 使用绑定器从左右两个停步状态提取的时间和距离数据。
    internal ForwardRunStop(RunStopTiming[] timings)
    {
        if (timings == null || timings.Length != 2 || Array.Exists(timings, t => t == null || !t.IsValid()))
            throw new ArgumentException("角色缺少有效的左右脚停步标定。");
        this.timings = timings;
    }

    // 每帧只消费一次移动目标的松开沿，沿面制动进度取自物理解算后的速度。
    internal CharacterMotion Select(BaseLayerPlayback playback, CharacterMotion gait, MotionSnapshot motion,
        bool hasInput, bool fullBody, float resistance, float dt)
    {
        bool released = hadInput && !hasInput;
        hadInput = hasInput;
        if (hasInput || fullBody || !motion.CanStand || motion.BlockedAtRest || !(resistance > 0f))
        {
            Cancel();
            return gait;
        }

        if (released && playback.Requested == CharacterMotion.RunForward)
            waiting = true;
        float distance = motion.SurfaceSpeed * motion.SurfaceSpeed / (2f * resistance);
        if (waiting)
        {
            // 与斜向步态共用 30° 入界；即使自由移动尚未切到侧跑，也要排除斜移。
            bool straight = Mathf.Abs(motion.SideSpeed) < motion.ForwardSpeed * 0.5773503f;
            if (!straight || (gait != CharacterMotion.RunForward && gait != CharacterMotion.WalkForward))
            {
                Cancel();
                return gait;
            }
            // 在真正切入的帧选脚，允许跑步循环在等待期间继续换脚。
            bool leftSupports = playback.LeftSupportsAtCurrentPhase();
            var timing = timings[leftSupports ? 1 : 0];
            if (distance > timing.remainingMeters[0])
                return CharacterMotion.RunForward;
            waiting = false;
            playing = timing;
            seconds = 0f;
            variant = leftSupports ? CharacterMotion.RunStopRightFoot : CharacterMotion.RunStopLeftFoot;
        }
        if (playing == null)
            return gait;

        if (motion.SurfaceSpeed > 0.05f)
            seconds = Mathf.Max(seconds, playing.TimeAtDistance(distance));
        else
            seconds = Mathf.Max(seconds, playing.TimeAtDistance(0f)) + dt;
        if (seconds < playing.duration)
            return variant;
        Cancel();
        return gait;
    }

    // 全身受击接管时清除制动段和旧移动输入沿。
    internal void Reset()
    {
        hadInput = false;
        Cancel();
    }

    // 撤销等待或正在播放的停步，松键沿只由新的移动输入重新武装。
    private void Cancel()
    {
        waiting = false;
        playing = null;
    }
}
