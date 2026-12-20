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
    internal float TimeAt(float fraction)
    {
        float slope = fraction < 0.5f ? angleTimes.y - angleTimes.x : angleTimes.z - angleTimes.y;
        return Mathf.Clamp01(angleTimes.y + (fraction - 0.5f) * 4f * slope);
    }
}

// 高速反向只登记起点，实际发生偏航后才选择左右和制动脚。
internal sealed class ForwardRunTurn
{
    private static readonly int TurnTime = Animator.StringToHash(CharacterMotionLayers.TurnTime);
    private readonly RunTurnTiming[] timings;
    private RunTurnTiming timing;
    private CharacterMotion motion;
    private Vector3 target, previous;
    private float side, degrees, progress, stalled;
    private float tailRate, tailSeconds;
    internal bool Active => previous != Vector3.zero;

    // 四个标定按转向与制动脚排列。
    internal ForwardRunTurn(RunTurnTiming[] timings) => this.timings = timings;

    // 清除未完成的转角与停滞计时。
    internal void Reset()
    {
        previous = Vector3.zero;
        side = degrees = progress = stalled = tailRate = tailSeconds = 0f;
    }

    // 仅接受近似直线前跑中的反向移动，横移和低速转身走普通混合。
    internal void Consider(in AnimationFrame frame)
    {
        Vector3 forward = frame.Motion.Forward;
        Vector3 travel = forward * frame.Motion.ForwardSpeed +
            Vector3.Cross(Vector3.up, forward) * frame.Motion.SideSpeed;
        Vector3 direction = frame.Target.Velocity.normalized;
        if (!frame.Straight || Vector3.Angle(forward, direction) < 150f ||
            Vector3.Angle(travel, direction) < 150f) return;
        Reset();
        previous = forward;
        target = direction;
    }

    // 按画面对应的实际偏航推进角度标定。反转和长时间受阻立即交还普通步态。
    internal AnimationPlaybackRequest? Advance(in AnimationFrame frame, GaitPhase phase,
        AnimationPlayback playback, out bool? exitLeft)
    {
        exitLeft = null;
        Vector3 forward = frame.Motion.Forward;
        if (Vector3.Angle(target, frame.Target.Velocity) > 35f)
        {
            Reset();
            return null;
        }
        float delta = Vector3.SignedAngle(previous, forward, Vector3.up);
        if (side == 0f && Mathf.Abs(delta) >= 0.1f)
        {
            side = Mathf.Sign(delta);
            int index = (side < 0f ? 0 : 2) + (phase.LeftSupports(playback) ? 1 : 0);
            motion = CharacterMotionLayers.TurnAt(index);
            if (timings == null || index >= timings.Length || !timings[index].IsValid() || !playback.Available(motion))
            {
                Reset();
                return null;
            }
            timing = timings[index];
        }
        stalled = side * delta > 0.001f ? 0f : stalled + frame.Delta;
        if (side * delta < -0.1f || stalled >= 0.35f)
        {
            Reset();
            return null;
        }
        if (side == 0f) return null;
        previous = forward;
        degrees += side * delta;
        float remaining = Vector3.Angle(forward, frame.Target.Velocity);
        // 用真实累计角程采样，输入方向略有变化时也不重算已播放部分。
        float sample = timing.TimeAt(degrees / 180f);
        if (remaining <= 2f)
        {
            exitLeft = phase.ExitSupport(timing.exitLeft);
            // 交接帧也要写入源动作，避免下一帧一次跳过两帧的角程。
            float previousSample = timing.TimeAt((degrees - side * delta) / 180f);
            tailRate = Mathf.Clamp((sample - previousSample) / Mathf.Max(frame.Delta, 0.001f), 0f, 1.2f);
            tailSeconds = ExitFade(frame.Fade);
            progress = sample;
            FadeOut(playback, 0f);
            previous = Vector3.zero;
            side = degrees = stalled = 0f;
            return null;
        }
        progress = Mathf.Max(progress, sample);
        return new AnimationPlaybackRequest(motion, frame.Fade * 1.4f, timeParameter: TurnTime, sample: progress);
    }

    // 掉头回到步态时为蹬离预留更长的交接时间，手动设为零时仍立即切换。
    internal static float ExitFade(float fade) => fade * 1.5f;

    // 淡出期间继续推进蹬离姿势，避免源动作停在最后一次角度采样上。
    internal void FadeOut(AnimationPlayback playback, float dt)
    {
        if (tailSeconds <= 0f) return;
        // 随着步态接管逐渐减弱源片段的推进，避免淡出末尾仍在快速换脚。
        tailSeconds -= dt;
        progress = Mathf.Min(1f, progress + tailRate * dt);
        tailRate *= Mathf.Exp(-dt / 0.12f);
        playback.SetParameters(new AnimationPlaybackRequest(motion, timeParameter: TurnTime, sample: progress));
    }
}
