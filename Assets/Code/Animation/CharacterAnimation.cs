using UnityEngine;

// 用基础层衔接全身动作，用带遮罩的上身层独立控制瞄准。
internal sealed class CharacterAnimation
{
    private const int Base = CharacterMotionLayers.Base, Upper = CharacterMotionLayers.Upper;
    private readonly Animator animator;
    private readonly GroundGaitSelector ground;
    private readonly CharacterAnimationSet.IdleMotion idle;
    private readonly GaitFootContacts[] gaits;
    private float StartPhase => gaits[CharacterMotionLayers.GaitIndex(CharacterMotion.WalkForward)].commonMarkers.x;
    private readonly CharacterRigPose pose;
    private readonly int[] hashes = new int[CharacterMotionLayers.MotionCount];
    private CharacterMotion requested;
    private ActionIntent lastBase, lastUpper;
    private float fadeStartPhase, fadeSeconds, upperWeight, rigWeight = 1f;
    private Vector2 lastContacts;
    private bool interruptedFade;
    private Vector2 interruptedContacts;
    private bool checkedLayout, ready;

    // 缓存状态完整路径与起步相位，模型位移仍交给刚体。
    internal CharacterAnimation(Animator animator, CharacterAnimationSet settings, GaitFootContacts[] gaits, CharacterRigPose pose)
    {
        this.animator = animator;
        this.pose = pose;
        this.gaits = gaits;
        idle = settings.idle;
        if (idle?.left == null || idle.right == null)
            throw new System.ArgumentException("动画标定缺少待机接触曲线。");
        if (gaits == null || gaits.Length != CharacterMotionLayers.GaitCount ||
            System.Array.Exists(gaits, gait => !gait || !(gait.duration > 0f) || gait.left == null || gait.right == null))
            throw new System.ArgumentException("角色的控制器步态数据缺失或无效，请检查模型的动画状态。");
        ground = new GroundGaitSelector(settings);
        fadeStartPhase = StartPhase;
        for (int i = 0; i < hashes.Length; i++)
            hashes[i] = CharacterMotionLayers.StateHash((CharacterMotion)i);
        animator.applyRootMotion = false;
    }

    // 确认两层的顺序和每个状态实际所在的层，再开始驱动角色。
    private bool BindController()
    {
        if (!animator.isActiveAndEnabled)
            return false;
        if (checkedLayout)
            return ready;
        if (animator.runtimeAnimatorController && !animator.isInitialized)
            return false;
        checkedLayout = true;
        if (!animator.runtimeAnimatorController || animator.layerCount != 2 ||
            animator.GetLayerIndex(CharacterMotionLayers.BaseName) != Base ||
            animator.GetLayerIndex(CharacterMotionLayers.UpperName) != Upper)
        {
            Debug.LogError("角色控制器需要 Base Layer 和 Upper Body 两层。", animator);
            return false;
        }
        for (int i = 0; i < hashes.Length; i++)
        {
            var motion = (CharacterMotion)i;
            if (!animator.HasState(CharacterMotionLayers.Layer(motion), hashes[i]))
            {
                Debug.LogError($"角色动画缺少状态 {motion}。", animator);
                return false;
            }
        }
        ready = true;
        ResetLayers();
        return true;
    }

    // 在本帧动画求值前提交基础状态切换、瞄准权重以及足部接触。
    internal void Apply(CharacterIntent intent, MotionSnapshot motion, float dt, float fadeTime, float turnTime)
    {
        if (!BindController())
            return;
        bool rolling = intent.Base.Action == CharacterAction.Roll;
        bool newRoll = rolling && (lastBase.Action != CharacterAction.Roll || lastBase.Sequence != intent.Base.Sequence);
        if (newRoll)
            ground.CancelPendingDownshift();
        var target = rolling ? CharacterMotion.Roll : ground.Select(motion, intent.Motion.Velocity.magnitude, dt, turnTime);
        lastContacts = UpdateBase(target, newRoll, dt, fadeTime);
        bool aiming = !intent.UsesFullBody && intent.Upper.Action == CharacterAction.Aim;
        if (aiming && (lastUpper.Action != intent.Upper.Action || lastUpper.Sequence != intent.Upper.Sequence))
            animator.Play(hashes[(int)CharacterMotion.Aim], Upper, 0f);
        lastBase = intent.Base;
        lastUpper = intent.Upper;
        float step = fadeTime > 0f ? dt / fadeTime : 1f;
        upperWeight = intent.UsesFullBody ? 0f : Mathf.MoveTowards(upperWeight, aiming ? 1f : 0f, step);
        rigWeight = intent.UsesFullBody ? 0f : Mathf.MoveTowards(rigWeight, 1f, step);
        animator.SetLayerWeight(Upper, upperWeight);
        pose?.Apply(rigWeight, lastContacts);
    }

    // 目标变更或新翻滚当帧发起淡化，同一目标继续当前播放。
    private Vector2 UpdateBase(CharacterMotion target, bool newRoll, float dt, float fadeTime)
    {
        float elapsed = dt * animator.speed;
        bool fading = animator.IsInTransition(Base);
        var sample = ReadBasePose(fading, elapsed);
        if (target == requested && !newRoll)
            return sample.contacts;

        // 保存发起这一段播放时的步态；翻滚从零起播，返回移动时仍能接上这一步。
        fadeStartPhase = sample.phase;
        interruptedFade = fading && fadeTime > 0f;
        if (interruptedFade)
            interruptedContacts = lastContacts;
        float entry = CharacterMotionLayers.IsGait(target) ? sample.phase : 0f;
        requested = target;
        fadeSeconds = fadeTime;
        int hash = hashes[(int)target];
        float length = CharacterMotionLayers.IsGait(target) ? gaits[CharacterMotionLayers.GaitIndex(target)].duration : 0f;
        if (fadeTime <= 0f)
            animator.Play(hash, Base, entry);
        else
            animator.CrossFadeInFixedTime(hash, fadeTime, Base, entry * length);
        if (interruptedFade)
            return interruptedContacts;
        float nextPhase = length > 0f ? Mathf.Repeat(entry + elapsed / length, 1f) : entry;
        return Vector2.Lerp(sample.contacts, Contacts(target, nextPhase), fadeTime > 0f ? elapsed / fadeTime : 1f);
    }

    // 读取上次求值后的公共步态相位，并预测本帧需要提交的足部接触。
    private (float phase, Vector2 contacts) ReadBasePose(bool fading, float elapsed)
    {
        var current = animator.GetCurrentAnimatorStateInfo(Base);
        var source = MotionOf(current.fullPathHash);
        bool sourceIsGait = CharacterMotionLayers.IsGait(source);
        float phase = sourceIsGait ? Mathf.Repeat(current.normalizedTime, 1f) : fadeStartPhase;
        if (!fading)
            return (source == CharacterMotion.Idle ? StartPhase : phase, SampleContacts(current, elapsed));

        var next = animator.GetNextAnimatorStateInfo(Base);
        float progress = Mathf.Clamp01(animator.GetAnimatorTransitionInfo(Base).normalizedTime);
        // 中断后的来源是上一段的混合姿势，原状态自己的播放进度已不能单独代表它。
        if (interruptedFade || requested == CharacterMotion.Roll)
            phase = fadeStartPhase;
        if (CharacterMotionLayers.IsGait(MotionOf(next.fullPathHash)))
        {
            float destination = Mathf.Repeat(next.normalizedTime, 1f);
            phase = interruptedFade || sourceIsGait ? BlendPhase(phase, destination, progress) : destination;
        }

        var from = interruptedFade ? interruptedContacts : SampleContacts(current, elapsed);
        float advance = fadeSeconds > 0f ? elapsed / fadeSeconds : 1f;
        return (phase, Vector2.Lerp(from, SampleContacts(next, elapsed), progress + advance));
    }

    // 沿循环中较短的方向混合步态相位，使跨过周期末端的左右脚步序连续。
    private static float BlendPhase(float from, float to, float weight)
    {
        from = Mathf.Repeat(from, 1f);
        float delta = Mathf.Repeat(to - from + 0.5f, 1f) - 0.5f;
        return Mathf.Repeat(from + delta * weight, 1f);
    }

    // 对当前状态或淡入状态分别预测本帧姿态进度，供接触曲线取样。
    private Vector2 SampleContacts(AnimatorStateInfo state, float elapsed)
    {
        float advance = state.length > 0f ? elapsed * state.speed * state.speedMultiplier / state.length : 0f;
        return Contacts(MotionOf(state.fullPathHash), Mathf.Repeat(state.normalizedTime + advance, 1f));
    }

    // 按实际状态的归一化进度采样双脚接触，翻滚时释放双脚。
    private Vector2 Contacts(CharacterMotion motion, float phase)
    {
        if (motion == CharacterMotion.Idle)
            return idle.Contacts(phase);
        return CharacterMotionLayers.IsGait(motion) ? gaits[CharacterMotionLayers.GaitIndex(motion)].Evaluate(phase) : Vector2.zero;
    }

    // 将 Animator 返回的基础层状态对应到步态数据。
    private CharacterMotion MotionOf(int hash)
    {
        for (int i = 0; i <= (int)CharacterMotion.Roll; i++)
            if (hashes[i] == hash)
                return (CharacterMotion)i;
        return CharacterMotion.Idle;
    }

    // 仅撤回上身覆盖并让基础层回到待机。
    private void ResetLayers()
    {
        animator.SetLayerWeight(Upper, 0f);
        animator.Play(hashes[(int)CharacterMotion.Idle], Base, 0f);
    }

    // 停用时释放姿态约束和瞄准覆盖。
    internal void Reset()
    {
        pose?.Apply(0f, Vector2.zero);
        if (ready && animator && animator.isActiveAndEnabled && animator.isInitialized)
            ResetLayers();
    }
}
