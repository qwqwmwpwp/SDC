using System;
using UnityEngine;

// 只读传递当前步态与承重脚，特殊动作无需读取或修改播放器。
internal readonly struct GaitObservation
{
    internal readonly CharacterMotion Previous;
    internal readonly bool LeftSupports;

    // 选择制动变体时使用最后一次完成求值的支撑姿态。
    internal GaitObservation(CharacterMotion previous, bool leftSupports)
    {
        Previous = previous;
        LeftSupports = leftSupports;
    }
}

// 保存一次步态选择结果，正常结束的掉头可以明确指定下一步的接地脚。
internal readonly struct GroundMotion
{
    internal readonly CharacterMotion Motion;
    internal readonly float Sample;
    internal readonly bool? ExitLeft;

    // 采样时间只对距离或角度驱动的非循环片段有效。
    internal GroundMotion(CharacterMotion motion, float sample = 0f, bool? exitLeft = null)
    {
        Motion = motion;
        Sample = sample;
        ExitLeft = exitLeft;
    }
}

// 在地面模式之间共享公共相位，保留上次真实支撑以处理双脚等权或腾空。
internal sealed class GaitPhase
{
    private static readonly int StopTime = Animator.StringToHash(CharacterMotionLayers.StopTime);
    private static readonly int TurnTime = Animator.StringToHash(CharacterMotionLayers.TurnTime);
    private readonly float[] durations;
    private readonly float leftContact, rightContact;
    private readonly FootSupportChannels feet;
    private readonly RunTurnTiming[] turns;
    private readonly Func<BaseLayerSample> readBase;
    private CharacterMotion previous;
    private float fadeStartPhase;
    private bool interruptedSource;
    private bool? lastSupport;
    private float? restart;
    private BaseLayerSample? snapshot;

    // 绑定控制器派生的两脚接地相位、循环时长和只读状态采样入口。
    internal GaitPhase(float[] durations, float leftContact, float rightContact, FootSupportChannels feet,
        RunTurnTiming[] turns, Func<BaseLayerSample> readBase)
    {
        if (durations == null || durations.Length != CharacterMotionLayers.GaitCount ||
            Array.Exists(durations, d => !(d > 0f)) || !(leftContact >= 0f && leftContact < 1f) ||
            !(rightContact >= 0f && rightContact < 1f) || leftContact == rightContact)
            throw new ArgumentException("角色缺少有效的步态时长或接地相位。");
        this.durations = durations;
        this.leftContact = leftContact;
        this.rightContact = rightContact;
        this.feet = feet;
        this.turns = turns;
        this.readBase = readBase;
        Reset();
    }

    // 全身动作接管或模型重绑时撤销上次移动中的相位历史。
    internal void Reset()
    {
        previous = CharacterMotion.Idle;
        fadeStartPhase = leftContact;
        interruptedSource = false;
        lastSupport = null;
        restart = null;
        snapshot = null;
    }

    // 每个地面帧记录最近有效承重脚，只在可能切入制动动作时查询公共相位。
    internal GaitObservation Observe(bool needsFoot)
    {
        snapshot = null;
        if (feet && Mathf.Abs(feet.leftSupport - feet.rightSupport) > 0.01f)
            lastSupport = feet.leftSupport > feet.rightSupport;
        return new GaitObservation(previous, needsFoot && LeftSupports());
    }

    // 把选片结果转换成播放器所需的起点、秒制偏移或逐帧采样参数。
    internal AnimationPlaybackRequest Request(in GroundMotion choice, float fade, bool moving)
    {
        CharacterMotion target = choice.Motion;
        bool gait = CharacterMotionLayers.IsGait(target);
        if (!moving && !CharacterMotionLayers.IsTurn(previous)) restart = null;
        float entry = 0f;
        if (previous != target)
        {
            BaseLayerSample state = snapshot ?? readBase();
            fadeStartPhase = CurrentPhase(state);
            interruptedSource = state.Fading && fade > 0f;
            if (CharacterMotionLayers.IsTurn(previous) && gait)
                restart = choice.ExitLeft.HasValue ? Contact(choice.ExitLeft.Value) : SupportPhase();
            else if (CharacterMotionLayers.IsStop(previous) && moving)
                restart = SupportPhase();
            if (gait)
            {
                entry = restart ?? fadeStartPhase;
                fadeStartPhase = entry;
                restart = null;
            }
            previous = target;
        }

        if (gait)
            return new AnimationPlaybackRequest(target, fade, entry, durations[CharacterMotionLayers.GaitIndex(target)]);
        int? parameter = CharacterMotionLayers.IsStop(target) ? StopTime :
            CharacterMotionLayers.IsTurn(target) ? TurnTime : (int?)null;
        return new AnimationPlaybackRequest(target, fade, timeParameter: parameter, sample: choice.Sample);
    }

    // 接地交界优先使用实际承重姿势，双脚等权时按步态周期选脚。
    private bool LeftSupports()
    {
        snapshot = readBase();
        float afterLeft = Mathf.Repeat(CurrentPhase(snapshot.Value) - leftContact, 1f);
        float leftSpan = Mathf.Repeat(rightContact - leftContact, 1f);
        float nearest = Mathf.Min(Mathf.Min(afterLeft, 1f - afterLeft), Mathf.Abs(afterLeft - leftSpan));
        if (nearest < 0.08f && feet && Mathf.Abs(feet.leftSupport - feet.rightSupport) > 0.1f)
            return feet.leftSupport > feet.rightSupport;
        return afterLeft < leftSpan;
    }

    // 以指定支撑脚的接地关键帧为周期起点。
    private float Contact(bool left) => left ? leftContact : rightContact;

    // 被打断时接回最近支撑段的中点，缺少观测时分别按掉头出口或停步制动脚恢复。
    private float SupportPhase()
    {
        int turn = CharacterMotionLayers.TurnIndex(previous);
        bool left = lastSupport ?? (turn >= 0 ? turns[turn].exitLeft : previous == CharacterMotion.RunStopLeftFoot);
        float contact = Contact(left);
        return Mathf.Repeat(contact + Mathf.Repeat(Contact(!left) - contact, 1f) * 0.5f, 1f);
    }

    // 在跨周期或混合中再次切换时沿最短方向恢复公共相位。
    private float CurrentPhase(in BaseLayerSample state)
    {
        bool sourceIsGait = CharacterMotionLayers.IsGait(state.Source);
        float phase = sourceIsGait ? Mathf.Repeat(state.Time, 1f) : fadeStartPhase;
        if (!state.Fading) return state.Source == CharacterMotion.Idle ? leftContact : phase;
        if (interruptedSource) phase = fadeStartPhase;
        if (!CharacterMotionLayers.IsGait(state.Destination)) return phase;

        float destination = Mathf.Repeat(state.NextTime, 1f);
        if (!interruptedSource && !sourceIsGait) return destination;
        float delta = Mathf.Repeat(destination - phase + 0.5f, 1f) - 0.5f;
        return Mathf.Repeat(phase + delta * state.Blend, 1f);
    }
}
