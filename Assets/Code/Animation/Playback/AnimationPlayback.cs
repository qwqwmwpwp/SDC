using UnityEngine;

// 唯一写入角色 Animator 的入口，按层提交参数和实际状态切换。
internal sealed class AnimationPlayback
{
    private const int Base = CharacterMotionLayers.Base, Upper = CharacterMotionLayers.Upper;
    private const int Gait = CharacterMotionLayers.Gait, Stop = CharacterMotionLayers.Stop, Turn = CharacterMotionLayers.Turn;
    private static readonly int MoveX = Animator.StringToHash(CharacterMotionLayers.MoveX);
    private static readonly int MoveZ = Animator.StringToHash(CharacterMotionLayers.MoveZ);
    private static readonly int RunWeight = Animator.StringToHash(CharacterMotionLayers.RunWeight);
    private static readonly int ArcWeight = Animator.StringToHash(CharacterMotionLayers.ArcWeight);
    private static readonly int GaitSpeed = Animator.StringToHash(CharacterMotionLayers.GaitSpeed);
    private static readonly int StopTime = Animator.StringToHash(CharacterMotionLayers.StopTime);
    private static readonly int TurnTime = Animator.StringToHash(CharacterMotionLayers.TurnTime);
    private static readonly int RaiseTime = Animator.StringToHash(RifleRaiseMotion.TimeParameter);
    private static readonly int[] hashes = new int[CharacterMotionLayers.MotionCount];
    private readonly Animator animator;
    private RuntimeAnimatorController controller;
    private bool? valid; // 未检查、校验失败和已就绪，失效后重新绑定。
    private bool Active => animator && animator.isActiveAndEnabled && animator.isInitialized;
    private readonly LayerState[] layers = new LayerState[CharacterMotionLayers.Count];
    private const int HitLayer = HitReactionLayer.Index;
    private bool hasHitLayer;
    private float[] hitLengths;
    private float moveX, moveZ, runWeight, arcWeight, gaitSpeed;

    private struct LayerState
    {
        public CharacterMotion motion;
        public float time, weight;
    }

    // 所有角色共享同一套状态路径，混合树子片段无需查找 Animator 状态。
    static AnimationPlayback()
    {
        for (int i = 0; i < hashes.Length; i++)
            if (!CharacterMotionLayers.IsNonState((CharacterMotion)i))
                hashes[i] = CharacterMotionLayers.StateHash((CharacterMotion)i);
    }

    internal AnimationPlayback(Animator animator)
    {
        this.animator = animator;
        animator.applyRootMotion = false;
    }

    // 让失效或重新绑定后的第一帧强制重发需求并恢复控制器初始状态。
    internal bool Bind(out bool firstPose)
    {
        firstPose = false;
        if (!Active)
        {
            valid = null;
            return false;
        }
        if (valid.HasValue && controller == animator.runtimeAnimatorController) return valid.Value;
        controller = animator.runtimeAnimatorController;
        valid = false;
        if (!controller || animator.layerCount < layers.Length || animator.layerCount > layers.Length + 1)
        {
            Debug.LogError("角色动画控制器层数不匹配。", animator);
            return false;
        }
        for (int layer = 0; layer < layers.Length; layer++)
        {
            if (animator.GetLayerName(layer) == CharacterMotionLayers.Name(layer)) continue;
            Debug.LogError($"角色动画第 {layer} 层应为 {CharacterMotionLayers.Name(layer)}。", animator);
            return false;
        }
        for (int i = 0; i < hashes.Length; i++)
        {
            var motion = (CharacterMotion)i;
            if (CharacterMotionLayers.Required(motion) && !Available(motion))
            {
                Debug.LogError($"角色动画缺少状态 {motion}。", animator);
                return false;
            }
        }
        // 五个核心层始终独立可用。旧控制器或局部片段缺失只影响对应的受击反馈。
        hitLengths = null;
        hasHitLayer = animator.layerCount > HitLayer && animator.GetLayerName(HitLayer) == HitReactionLayer.Name;
        valid = true;
        firstPose = true;
        Reset();
        return true;
    }

    internal bool Available(CharacterMotion motion) =>
        animator.HasState(CharacterMotionLayers.Layer(motion), hashes[(int)motion]);

    internal float GaitPhase => Mathf.Repeat(animator.GetCurrentAnimatorStateInfo(Gait).normalizedTime, 1f);

    // 淡入从片段内的秒数开始，直接定位则使用归一化相位。
    internal void PlayBase(CharacterMotion motion, float fade = 0f, float elapsed = 0f, float duration = 0f)
    {
        int hash = hashes[(int)motion];
        if (fade > 0f) animator.CrossFadeInFixedTime(hash, fade, Base, elapsed);
        else animator.Play(hash, Base, duration > 0f ? Mathf.Clamp01(elapsed / duration) : 0f);
    }

    // 层从下往上覆盖。按剩余份额反算局部权重，保证各动作最终占比与模块提交的相同。
    internal void Submit(in MovementPose pose)
    {
        float belowTurn = 1f - pose.Turn.Weight;
        float belowStop = belowTurn - pose.Stop.Weight;
        SetWeight(Gait, Relative(pose.GaitWeight, belowStop));
        SetWeight(Stop, Relative(pose.Stop.Weight, belowTurn));
        SetWeight(Turn, pose.Turn.Weight);
        if (pose.GaitWeight > 0f)
        {
            SetFloat(MoveX, pose.Gait.Direction.x, ref moveX);
            SetFloat(MoveZ, pose.Gait.Direction.y, ref moveZ);
            SetFloat(RunWeight, pose.Gait.Run, ref runWeight);
            SetFloat(ArcWeight, pose.Gait.Arc, ref arcWeight);
            SetFloat(GaitSpeed, pose.Gait.Speed, ref gaitSpeed);
            if (pose.Entry.HasValue)
                animator.Play(hashes[(int)CharacterMotion.Locomotion], Gait, pose.Entry.Value);
        }
        if (pose.Stop.Weight > 0f) Sample(Stop, pose.Stop.Motion, StopTime, pose.Stop.Time);
        if (pose.Turn.Weight > 0f) Sample(Turn, pose.Turn.Motion, TurnTime, pose.Turn.Time);
    }

    internal void SubmitUpper(CharacterMotion motion, float phase, float weight)
    {
        SetWeight(Upper, weight);
        Sample(Upper, motion, RaiseTime, phase);
    }

    // 外部采样的层只在片段变化时切换状态，同片段重播由采样时间直接定位。
    private void Sample(int layer, CharacterMotion motion, int parameter, float time)
    {
        ref var state = ref layers[layer];
        SetFloat(parameter, time, ref state.time);
        if (state.motion == motion) return;
        animator.Play(hashes[(int)motion], layer, 0f);
        state.motion = motion;
    }

    private static float Relative(float weight, float remaining) =>
        remaining > 0f ? Mathf.Clamp01(weight / remaining) : 0f;

    private void SetWeight(int layer, float weight)
    {
        if (layers[layer].weight == weight) return;
        animator.SetLayerWeight(layer, weight);
        layers[layer].weight = weight;
    }

    private void SetFloat(int parameter, float value, ref float cached)
    {
        if (cached == value) return;
        animator.SetFloat(parameter, value);
        cached = value;
    }

    internal void ClearUpper() => SetWeight(Upper, 0f);

    // 仅在首次需要受击时检查片段。空状态也能通过 HasState，需同时确认片段已导入。
    internal float HitDuration(HitMotion motion)
    {
        if (!hasHitLayer) return 0f;
        if (hitLengths == null)
        {
            hitLengths = new float[HitReactionLayer.Names.Length];
            foreach (var clip in controller.animationClips)
            {
                if (!clip || clip.isLooping) continue;
                int index = System.Array.IndexOf(HitReactionLayer.Names, clip.name);
                if (index >= 0 && animator.HasState(HitLayer, HitReactionLayer.Hashes[index]))
                    hitLengths[index] = clip.length;
            }
        }
        return hitLengths[(int)motion];
    }

    internal void StartHit(HitMotion motion, float fade)
    {
        int hash = HitReactionLayer.Hashes[(int)motion];
        if (fade > 0f) animator.CrossFadeInFixedTime(hash, fade, HitLayer, 0f);
        else animator.Play(hash, HitLayer, 0f);
    }

    internal float HitPhase()
    {
        var state = animator.IsInTransition(HitLayer) ? animator.GetNextAnimatorStateInfo(HitLayer) :
            animator.GetCurrentAnimatorStateInfo(HitLayer);
        return state.normalizedTime;
    }

    internal void SetHitWeight(float weight)
    {
        if (hasHitLayer && CanSubmit) animator.SetLayerWeight(HitLayer, weight);
    }

    // 过渡中只关心接管骨骼的目标状态。
    internal bool PlayingBefore(CharacterMotion motion, float phase)
    {
        var state = animator.IsInTransition(Base) ? animator.GetNextAnimatorStateInfo(Base) :
            animator.GetCurrentAnimatorStateInfo(Base);
        return state.fullPathHash == hashes[(int)motion] && state.normalizedTime < phase;
    }

    // 控制器失效期间禁止向旧图提交指令。
    internal bool CanSubmit => valid == true && Active && animator.runtimeAnimatorController == controller;

    // 起势是可选的同名导入片段。控制器即使保留了空状态，也不能把角色留在空动画上。
    internal bool HasDeathIntro(CharacterMotion motion)
    {
        if (!CanSubmit || !Available(motion)) return false;
        string name = motion.ToString();
        foreach (var clip in controller.animationClips)
            if (clip && clip.name == name) return true;
        return false;
    }

    // 停用和重绑时清空外部采样值，恢复默认基础姿势。
    internal void Reset()
    {
        if (!CanSubmit) return;
        // 重绑后首次展示步态需重写全部参数，即使数值和旧控制器相同。
        moveX = moveZ = runWeight = arcWeight = gaitSpeed = float.NaN;
        animator.SetFloat(StopTime, 0f);
        animator.SetFloat(TurnTime, 0f);
        animator.SetFloat(RaiseTime, 0f);
        System.Array.Clear(layers, 0, layers.Length);
        for (int i = 1; i < layers.Length; i++) animator.SetLayerWeight(i, 0f);
        SetHitWeight(0f);
        PlayBase(CharacterMotion.Idle);
    }
}
