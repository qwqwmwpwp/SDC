using UnityEngine;

// 本帧目标与画面同步的运动观测分开传递，特殊动画只读运动侧给出的制动距离。
internal readonly struct AnimationFrame
{
    internal readonly MotionSnapshot Motion;
    internal readonly MotionTarget Target;
    internal readonly float StopDistance, Delta, Fade;
    internal bool Straight => Mathf.Abs(Motion.SideSpeed) < Motion.ForwardSpeed * 0.5773503f;

    // 速度单位为米/秒，时间参数单位为秒。
    internal AnimationFrame(MotionSnapshot motion, MotionTarget target, float stopDistance, float delta, float fade)
    {
        Motion = motion;
        Target = target;
        StopDistance = stopDistance;
        Delta = delta;
        Fade = fade;
    }
}

// 统一管理普通移动与特殊动作的交接。自由和定向移动使用同一棵混合树。
internal sealed class LocomotionAnimation
{
    private readonly AnimationPlayback playback;
    private readonly CharacterAnimationSet settings;
    private readonly GaitPhase phase;
    private readonly ForwardRunStop stop;
    private readonly ForwardRunTurn turn;
    private readonly float runThreshold;
    private bool hadFreeInput, special, moving;
    private GaitBlend gait;
    private float stoppedSeconds;

    // 两类特殊动作仅共享支撑观测，不相互读写运行状态。
    internal LocomotionAnimation(AnimationPlayback playback, CharacterAnimationSet settings, GaitPhase phase,
        RunStopTiming[] stops, RunTurnTiming[] turns)
    {
        settings.ValidateBindings();
        this.playback = playback;
        this.settings = settings;
        this.phase = phase;
        stop = new ForwardRunStop(stops);
        turn = new ForwardRunTurn(turns);
        runThreshold = Mathf.Lerp(settings.walk.forwardSpeed, settings.run.forwardSpeed, 0.55f);
    }

    // 在全身行为或控制器重绑边界清理历史，切换瞄准不重启步态。
    internal void Reset()
    {
        stop.Reset();
        turn.Reset();
        phase.Reset();
        hadFreeInput = special = moving = false;
        stoppedSeconds = 0f;
        gait = default;
    }

    // 特殊动作不适用或缺少资源时，当前帧直接回落到基础步态。
    internal AnimationPlaybackRequest Select(in AnimationFrame frame)
    {
        phase.Observe();
        var m = frame.Motion;
        bool free = frame.Target.Mode == MovementMode.Free;
        bool input = frame.Target.Velocity != Vector3.zero;
        bool released = hadFreeInput && !input;
        hadFreeInput = free && input;
        turn.FadeOut(playback, frame.Delta);
        bool? exitLeft = null;
        AnimationPlaybackRequest? action = null;
        if (free && m.CanStand && !m.BlockedAtRest)
        {
            bool fast = m.ForwardSpeed >= runThreshold;
            if (input)
            {
                stop.Reset();
                if (frame.Target.Velocity.sqrMagnitude < runThreshold * runThreshold) turn.Reset();
                else if (turn.Active) action = turn.Advance(frame, phase, playback, out exitLeft);
                else if (fast) turn.Consider(frame);
            }
            else
            {
                turn.Reset();
                if (stop.Active || (released && fast))
                    action = stop.Select(frame, released && fast, phase, playback);
            }
        }
        else
        {
            stop.Reset();
            turn.Reset();
        }

        if (action.HasValue)
        {
            special = true;
            gait = default;
            return action.Value;
        }
        float speedSquared = m.SideSpeed * m.SideSpeed + m.ForwardSpeed * m.ForwardSpeed;
        // 换向经过零速时短暂保留原循环，避免同一次反向输入连续切入待机再重新起步。
        bool crossing = moving && input && !m.BlockedAtRest && speedSquared < 0.0025f;
        stoppedSeconds = crossing ? stoppedSeconds + frame.Delta : 0f;
        if (crossing && stoppedSeconds <= 0.06f && gait.Speed > 0f)
            return new AnimationPlaybackRequest(CharacterMotion.Locomotion, frame.Fade);
        moving = speedSquared >= (moving ? 0.0025f : 0.01f);
        if (!moving)
        {
            // 中断收势后，输入可能早于物理起步一帧。保留支撑脚直到真正回到循环。
            special &= input;
            gait = default;
            return new AnimationPlaybackRequest(CharacterMotion.Idle, frame.Fade);
        }

        float entry = phase.Entry(special, exitLeft);
        special = false;
        gait = new GaitBlend(m, settings, free, gait, frame.Delta);
        playback.SetGait(gait);
        float fade = exitLeft.HasValue ? ForwardRunTurn.ExitFade(frame.Fade) : frame.Fade;
        return new AnimationPlaybackRequest(CharacterMotion.Locomotion, fade, entry);
    }
}
