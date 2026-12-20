using UnityEngine;

// 本帧行为目标与用于显示的物理观测分开传递，移动模块不另算一遍加减速。
internal readonly struct AnimationFrame
{
    internal readonly MotionSnapshot Motion;
    internal readonly MotionTarget Target;
    internal readonly float Speed, StopDistance, Delta, Fade;
    internal readonly Vector3 Velocity;
    internal bool AtRest => Speed <= MotionSnapshot.RestSpeed;
    internal bool Free => Target.Mode == MovementMode.Free;
    internal bool Input => Target.Velocity != Vector3.zero;
    internal bool Grounded => Motion.CanStand && !Motion.BlockedAtRest;
    internal bool Straight => Mathf.Abs(Motion.SideSpeed) < Motion.ForwardSpeed * 0.5773503f;

    internal AnimationFrame(MotionSnapshot motion, MotionTarget target, float stopDistance, float delta, float fade)
    {
        Motion = motion;
        Target = target;
        Velocity = motion.Forward * motion.ForwardSpeed +
            Vector3.Cross(Vector3.up, motion.Forward) * motion.SideSpeed;
        Speed = motion.CanStand ? motion.SurfaceSpeed : Velocity.magnitude;
        StopDistance = stopDistance;
        Delta = delta;
        Fade = fade;
    }
}

// 一个特殊动作在一层只保留一个实例。被打断时沿最后的采样速度收势，不再跟随已撤销的目标。
internal struct ActionSample
{
    internal CharacterMotion Motion;
    internal float Weight, Time;
    private float rate;

    internal bool CanReplace => Weight <= 0.05f;

    internal ActionSample(CharacterMotion motion, float time)
    {
        Motion = motion;
        Time = time;
        Weight = rate = 0f;
    }

    internal void Advance(float sample, float dt)
    {
        sample = Mathf.Clamp(sample, Time, 1f);
        if (dt > 0f) rate = (sample - Time) / dt;
        Time = sample;
    }

    // 只在中断或片尾使用短暂的姿势平滑；正常制动、转身和发力直接跟随运动观测。
    internal void Release(float dt, float takeover)
    {
        Fade(dt, Mathf.Exp(-dt * Mathf.Lerp(18f, 35f, takeover)));
        if (Weight < 0.01f) this = default;
    }

    internal void Fade(float dt, float decay)
    {
        Time = Mathf.Min(1f, Time + Mathf.Min(rate, 1.5f) * dt);
        rate *= decay;
        Weight *= decay;
    }
}

// 向播放器一次提交各动作的最终占比及采样位置，未用份额留给基础层。
internal struct MovementPose
{
    internal ActionSample Stop, Turn;
    internal GaitBlend Gait;
    internal float GaitWeight;
    internal float? Entry;
    internal readonly float Total => GaitWeight + Stop.Weight + Turn.Weight;
}

internal sealed class LocomotionAnimation
{
    private readonly AnimationPlayback playback;
    private readonly CharacterAnimationSet settings;
    private readonly GaitPhase phase;
    private readonly ForwardRunStop stop;
    private readonly ForwardRunTurn turn;
    private readonly float runThreshold;
    private bool hadFreeInput;
    private float stillSeconds, bridgeSeconds;
    private float bodyFade, remaining;
    private MovementPose previous;

    internal LocomotionAnimation(AnimationPlayback playback, CharacterAnimationSet settings, GaitPhase phase,
        RunStopTiming[] stops, RunTurnTiming[] turns)
    {
        settings.ValidateBindings();
        this.playback = playback;
        this.settings = settings;
        this.phase = phase;
        stop = new ForwardRunStop(stops, settings);
        turn = new ForwardRunTurn(turns, settings);
        runThreshold = Mathf.Lerp(settings.walk.forwardSpeed, settings.run.forwardSpeed, 0.55f);
    }

    internal void Reset()
    {
        stop.Reset();
        turn.Reset();
        phase.Reset();
        hadFreeInput = false;
        stillSeconds = bridgeSeconds = bodyFade = remaining = 0f;
        previous = default;
    }

    // 全身动作先接管可见的待机份额，再接管移动份额，整个过程只用原有的一段淡入时间。
    internal float BeginFullBody(float fade)
    {
        bodyFade = fade;
        remaining = 1f;
        return fade * Mathf.Clamp01(1f - previous.Total);
    }

    internal void FadeMovement(float dt)
    {
        float total = previous.Total;
        if (total <= 0f) return;
        remaining = bodyFade > 0f ? Mathf.Max(0f, remaining - dt / bodyFade) : 0f;
        float ratio = Mathf.Min(1f, remaining / total);
        // 保持三个动作的相对贡献，去掉首次进入标记，让步态继续自然播放。
        previous.Stop.Fade(dt, ratio);
        previous.Turn.Fade(dt, ratio);
        previous.GaitWeight *= ratio;
        previous.Entry = null;
        playback.Submit(previous);
    }

    internal MovementPose Select(in AnimationFrame frame)
    {
        phase.Observe(frame.Delta);
        bool released = hadFreeInput && !frame.Input;
        hadFreeInput = frame.Free && frame.Input;
        if (frame.AtRest && !frame.Input && previous.Total <= 0f && !turn.Active && !stop.Active)
        {
            stillSeconds = bridgeSeconds = 0f;
            return default;
        }
        bool running = frame.Motion.ForwardSpeed >= runThreshold && frame.Straight;
        bool freeGround = frame.Free && frame.Grounded;
        // 连续输入可能领先求解及其画面插值各一步。持续顶墙时不无限保留旧步态。
        stillSeconds = frame.Input && frame.AtRest ? stillSeconds + frame.Delta : 0f;
        bool awaitingStep = frame.Grounded && frame.Input && frame.AtRest && stillSeconds <= 2f * Time.fixedDeltaTime;
        var braking = stop.Update(frame, freeGround && !frame.Input, released && running, awaitingStep, phase, previous);
        var pivot = turn.Update(frame, freeGround && frame.Target.Velocity.sqrMagnitude >= runThreshold * runThreshold,
            running, phase, previous);

        // 新动作优先接管，另一个动作只从剩余份额中收势。
        if (turn.Active) braking.Weight *= 1f - pivot.Weight;
        else pivot.Weight *= 1f - braking.Weight;
        bool reversing = frame.Grounded && frame.Input && Vector3.Dot(frame.Velocity, frame.Target.Velocity) <= 0f;
        var from = previous.GaitWeight > 0f ? previous.Gait : default;
        var gait = new GaitBlend(frame, settings, from, stop.Braking || turn.Braking, reversing);
        float stride = Mathf.InverseLerp(MotionSnapshot.RestSpeed, settings.walk.Reference(gait.Direction), frame.Speed);
        float moving = turn.Active || stop.Braking ? 1f : Mathf.SmoothStep(0f, 1f, stride);

        // 换向过零和特殊动作交接时短暂保留旧占比，随后用同一淡入时长撤掉保底。
        bool crossing = reversing || previous.Stop.Weight > 0f || previous.Turn.Weight > 0f;
        float carry = 0f;
        if (!frame.Grounded || !frame.Input || (frame.AtRest && !awaitingStep) ||
            moving >= 1f || (!crossing && moving >= previous.Total))
            bridgeSeconds = 0f;
        else if (crossing || bridgeSeconds > 0f)
        {
            bridgeSeconds += frame.Delta;
            float ceiling = Mathf.InverseLerp(2f * frame.Fade, frame.Fade, bridgeSeconds);
            carry = Mathf.Min(previous.Total, ceiling);
        }
        float available = Mathf.Max(0f, 1f - pivot.Weight - braking.Weight);
        float weight = Mathf.Min(available, Mathf.Max(available * moving, carry - pivot.Weight - braking.Weight));
        float? entry = previous.GaitWeight <= 0f && weight > 0f ? phase.Entry(previous, gait) : null;
        previous = new MovementPose { Stop = braking, Turn = pivot, Gait = gait, GaitWeight = weight, Entry = entry };
        return previous;
    }
}
