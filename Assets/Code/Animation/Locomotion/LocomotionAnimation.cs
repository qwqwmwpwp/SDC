using UnityEngine;

// 本帧行为目标与用于显示的物理观测分开传递，移动模块不另算一遍加减速。
internal readonly struct AnimationFrame
{
    internal readonly MotionSnapshot Motion;
    internal readonly MotionTarget Target;
    internal readonly float Speed, StopDistance, Delta, Fade;
    internal readonly Vector3 Velocity;
    internal const float RestSpeed = 0.05f;
    internal bool AtRest => Speed <= RestSpeed;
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
    private int parameter;

    internal AnimationPlaybackRequest Request =>
        new AnimationPlaybackRequest(Motion, timeParameter: parameter, sample: Time);

    internal ActionSample(CharacterMotion motion, int parameter, float time)
    {
        Motion = motion;
        this.parameter = parameter;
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
        float decay = Mathf.Exp(-dt * Mathf.Lerp(18f, 35f, Mathf.Clamp01(takeover)));
        Time = Mathf.Min(1f, Time + Mathf.Min(rate, 1.5f) * dt);
        rate *= decay;
        Weight *= decay;
        if (Weight < 0.01f) this = default;
    }
}

// 向播放器一次提交各动作的最终占比及采样位置，未用份额留给基础层。
internal readonly struct MovementPose
{
    internal readonly ActionSample Stop, Turn;
    internal readonly GaitBlend Gait;
    internal readonly float GaitWeight;
    internal readonly float? Entry;
    internal float Total => GaitWeight + Stop.Weight + Turn.Weight;

    internal MovementPose(in ActionSample stop, in ActionSample turn, in GaitBlend gait, float weight, float? entry)
    {
        Stop = stop;
        Turn = turn;
        Gait = gait;
        GaitWeight = weight;
        Entry = entry;
    }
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
    private float carry, stillSeconds;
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
        carry = stillSeconds = 0f;
        previous = default;
    }

    internal MovementPose Select(in AnimationFrame frame)
    {
        phase.Observe();
        bool released = hadFreeInput && !frame.Input;
        hadFreeInput = frame.Free && frame.Input;
        bool running = frame.Motion.ForwardSpeed >= runThreshold && frame.Straight;
        bool freeGround = frame.Free && frame.Grounded;
        // 连续输入可能领先求解及其画面插值各一步。持续顶墙时不无限保留旧步态。
        stillSeconds = frame.Input && frame.AtRest ? stillSeconds + frame.Delta : 0f;
        bool awaitingStep = frame.Grounded && frame.Input && frame.AtRest && stillSeconds <= 2f * Time.fixedDeltaTime;
        var braking = stop.Update(frame, freeGround && !frame.Input, released && running, awaitingStep,
            phase, previous, playback);
        var pivot = turn.Update(frame, freeGround && frame.Target.Velocity.sqrMagnitude >= runThreshold * runThreshold,
            running, phase, previous, playback);

        // 新动作优先接管，另一个动作只从剩余份额中收势。
        if (turn.Active) braking.Weight *= 1f - pivot.Weight;
        else pivot.Weight *= 1f - braking.Weight;
        bool reversing = frame.Grounded && frame.Input && Vector3.Dot(frame.Velocity, frame.Target.Velocity) <= 0f;
        var from = previous.GaitWeight > 0f ? previous.Gait : default;
        var gait = new GaitBlend(frame, settings, from, stop.Braking || turn.Braking, reversing);
        float stride = Mathf.InverseLerp(AnimationFrame.RestSpeed, settings.walk.Reference(gait.Direction), frame.Speed);
        float moving = turn.Active || stop.Braking ? 1f : Mathf.SmoothStep(0f, 1f, stride);

        // 过零两侧保留已有的非待机份额，收势让出的权重直接交给迈步。
        if (!frame.Grounded || !frame.Input || (frame.AtRest && !awaitingStep)) carry = 0f;
        else if (reversing || previous.Stop.Weight > 0f || previous.Turn.Weight > 0f)
            carry = Mathf.Clamp01(previous.Total);
        else if (moving >= carry || frame.Speed >= frame.Target.Velocity.magnitude) carry = 0f;
        float available = Mathf.Max(0f, 1f - pivot.Weight - braking.Weight);
        float weight = Mathf.Min(available, Mathf.Max(available * moving, carry - pivot.Weight - braking.Weight));
        float? entry = previous.GaitWeight <= 0f && weight > 0f ? phase.Entry(previous, gait, playback) : (float?)null;
        previous = new MovementPose(braking, pivot, gait, weight, entry);
        return previous;
    }
}
