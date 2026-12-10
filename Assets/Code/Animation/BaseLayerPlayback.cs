using UnityEngine;

// 唯一驱动基础层的播放与切换，维护各次切换之间的公共步态相位。
internal sealed class BaseLayerPlayback
{
    private const int Layer = CharacterMotionLayers.Base;
    private readonly Animator animator;
    private readonly int[] hashes;
    private readonly float[] gaitDurations;
    private readonly float startPhase, rightContactPhase;
    private readonly FootSupportChannels feet;
    private static readonly int StopTimeId = Animator.StringToHash(CharacterMotionLayers.StopTime);
    private static readonly int TurnTimeId = Animator.StringToHash(CharacterMotionLayers.TurnTime);
    private float? restartPhase;
    private CharacterMotion requested;
    private float fadeStartPhase;
    private bool interruptedSource;
    internal CharacterMotion Requested => requested;

    // 绑定状态及步态时长，待机起步使用前走片段的公共接地点。
    internal BaseLayerPlayback(Animator animator, int[] hashes, float[] gaitDurations, float startPhase, float rightContactPhase)
    {
        this.animator = animator;
        this.hashes = hashes;
        this.gaitDurations = gaitDurations;
        this.startPhase = startPhase;
        this.rightContactPhase = rightContactPhase;
        feet = animator.GetComponent<FootSupportChannels>();
    }

    // 恢复基础层默认状态并清除上一轮播放的过渡记录。
    internal void ResetToIdle()
    {
        AnimationPlaybackCommand.Observe(animator, Layer, CharacterMotion.Idle, requested, false, 0f, 0f, 0f);
        requested = CharacterMotion.Idle;
        fadeStartPhase = startPhase;
        interruptedSource = false;
        restartPhase = null;
        animator.SetFloat(StopTimeId, 0f);
        animator.SetFloat(TurnTimeId, 0f);
        animator.Play(hashes[(int)requested], Layer, 0f);
    }

    // 逐帧提交专用动作时间，只在状态切换时衔接基础层的姿势与相位。
    internal void Update(CharacterMotion target, float fadeTime, float stopTime, float turnTime, bool moving,
        float bodySeconds = 0f, float bodyDuration = 0f)
    {
        if (CharacterMotionLayers.IsStop(target))
            animator.SetFloat(StopTimeId, stopTime);
        if (CharacterMotionLayers.IsTurn(target))
            animator.SetFloat(TurnTimeId, turnTime);
        if (!moving && (!CharacterMotionLayers.IsTurn(requested) || !CharacterMotionLayers.IsGait(target)))
            restartPhase = null;
        if (target == requested)
            return;
        bool fading = animator.IsInTransition(Layer);
        fadeStartPhase = CurrentPhase();
        if (CharacterMotionLayers.IsStop(requested) && moving)
            restartPhase = SupportPhase();
        interruptedSource = fading && fadeTime > 0f;
        var previous = requested;
        requested = target;
        bool isGait = CharacterMotionLayers.IsGait(target);
        if (isGait && restartPhase.HasValue)
        {
            fadeStartPhase = restartPhase.Value;
            restartPhase = null;
        }
        float entry = isGait ? fadeStartPhase : 0f;
        float length = isGait ? gaitDurations[CharacterMotionLayers.GaitIndex(target)] : 0f;
        if (bodyDuration > 0f)
        {
            entry = Mathf.Clamp01(bodySeconds / bodyDuration);
            length = bodyDuration;
        }
        AnimationPlaybackCommand.Observe(animator, Layer, target, previous, fadeTime > 0f, Mathf.Max(0f, fadeTime), entry, entry * length);
        if (fadeTime <= 0f)
            animator.Play(hashes[(int)target], Layer, entry);
        else
            animator.CrossFadeInFixedTime(hashes[(int)target], fadeTime, Layer, entry * length);
    }

    // 掉头落地接入同脚接触相位，中途退出时使用上一帧实际承重姿势。
    internal void LeaveTurn(bool? exitLeft)
    {
        restartPhase = exitLeft.HasValue ? (exitLeft.Value ? startPhase : rightContactPhase) : SupportPhase();
    }

    // 从实际混合相位判断入口承重脚，兼容参考接地点跨周期边界。
    internal bool LeftSupportsAtCurrentPhase()
    {
        float phase = CurrentPhase();
        float afterLeft = Mathf.Repeat(phase - startPhase, 1f);
        float leftSpan = Mathf.Repeat(rightContactPhase - startPhase, 1f);
        // 接地交界优先匹配实际混合姿势；双脚悬空时仍可按相位选脚。
        float nearestContact = Mathf.Min(Mathf.Min(afterLeft, 1f - afterLeft), Mathf.Abs(afterLeft - leftSpan));
        if (nearestContact < 0.08f && feet && Mathf.Abs(feet.leftSupport - feet.rightSupport) > 0.1f)
            return feet.leftSupport > feet.rightSupport;
        return afterLeft < leftSpan;
    }

    // 停步被打断时用上一轮已求值的双脚曲线定位同脚支撑段。
    private float SupportPhase()
    {
        // 腾空或双脚等权时按本段制动脚接回，避免两种停步都从同一只脚起跑。
        bool left = feet && !Mathf.Approximately(feet.leftSupport, feet.rightSupport)
            ? feet.leftSupport > feet.rightSupport : requested == CharacterMotion.RunStopLeftFoot;
        float contact = left ? startPhase : rightContactPhase;
        float other = left ? rightContactPhase : startPhase;
        return Mathf.Repeat(contact + Mathf.Repeat(other - contact, 1f) * 0.5f, 1f);
    }

    // 从 Animator 当前状态与交叉淡化目标读取这一帧的公共相位。
    private float CurrentPhase()
    {
        var current = animator.GetCurrentAnimatorStateInfo(Layer);
        bool fading = animator.IsInTransition(Layer);
        var next = fading ? animator.GetNextAnimatorStateInfo(Layer) : default;
        float progress = fading ? Mathf.Clamp01(animator.GetAnimatorTransitionInfo(Layer).normalizedTime) : 0f;
        return PhaseAtSwitch(MotionOf(current.fullPathHash), current, fading, next, progress);
    }

    // 从当前状态或正在过渡的两段步态恢复公共相位。
    private float PhaseAtSwitch(CharacterMotion source, AnimatorStateInfo current, bool fading,
        AnimatorStateInfo next, float progress)
    {
        bool sourceIsGait = CharacterMotionLayers.IsGait(source);
        float phase = sourceIsGait ? Mathf.Repeat(current.normalizedTime, 1f) : fadeStartPhase;
        if (!fading)
            return source == CharacterMotion.Idle ? startPhase : phase;
        if (interruptedSource)
            phase = fadeStartPhase;
        if (!CharacterMotionLayers.IsGait(MotionOf(next.fullPathHash)))
            return phase;

        float destination = Mathf.Repeat(next.normalizedTime, 1f);
        if (!interruptedSource && !sourceIsGait)
            return destination;
        // 始终沿循环较短的一侧插值，使跨过周期末端的左右脚步序连续。
        float delta = Mathf.Repeat(destination - phase + 0.5f, 1f) - 0.5f;
        return Mathf.Repeat(phase + delta * progress, 1f);
    }

    // 将基础层完整路径哈希还原为项目定义的动作。
    private CharacterMotion MotionOf(int hash)
    {
        return (CharacterMotion)System.Array.IndexOf(hashes, hash);
    }
}
