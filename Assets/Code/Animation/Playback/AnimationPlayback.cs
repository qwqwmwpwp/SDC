using UnityEngine;

// 保存一次读取的基础层混合信息，供死亡起势交接使用。
internal readonly struct BaseLayerSample
{
    internal readonly CharacterMotion Source, Destination;
    internal readonly float Time, NextTime;
    internal readonly bool Fading;

    // 对应最近求值的当前片段与正在淡入的片段。
    internal BaseLayerSample(CharacterMotion source, float time, CharacterMotion destination,
        float nextTime, bool fading)
    {
        Source = source;
        Time = time;
        Destination = destination;
        NextTime = nextTime;
        Fading = fading;
    }
}

// 唯一写入角色 Animator 的入口，按层提交参数和实际状态切换。
internal sealed class AnimationPlayback
{
    private const int Base = CharacterMotionLayers.Base, Upper = CharacterMotionLayers.Upper;
    private static readonly int MoveX = Animator.StringToHash(CharacterMotionLayers.MoveX);
    private static readonly int MoveZ = Animator.StringToHash(CharacterMotionLayers.MoveZ);
    private static readonly int RunWeight = Animator.StringToHash(CharacterMotionLayers.RunWeight);
    private static readonly int ArcWeight = Animator.StringToHash(CharacterMotionLayers.ArcWeight);
    private static readonly int GaitSpeed = Animator.StringToHash(CharacterMotionLayers.GaitSpeed);
    private readonly Animator animator;
    private readonly int[] hashes = new int[CharacterMotionLayers.MotionCount];
    private readonly CharacterMotion[] previous = new CharacterMotion[CharacterMotionLayers.Count];
    private readonly uint[] sequences = new uint[CharacterMotionLayers.Count];
    private readonly float[] weights = new float[CharacterMotionLayers.Count];
    private RuntimeAnimatorController controller;
    private bool checkedLayout;
    internal bool Ready { get; private set; }

    // 只缓存本角色需要的控制器路径，角色位移仍由物理推进。
    internal AnimationPlayback(Animator animator)
    {
        this.animator = animator;
        for (int i = 0; i < hashes.Length; i++)
            hashes[i] = CharacterMotionLayers.StateHash((CharacterMotion)i);
        animator.applyRootMotion = false;
    }

    // 让失效或重新绑定后的第一帧强制重发需求并恢复控制器初始状态。
    internal bool Bind(out bool firstPose)
    {
        firstPose = false;
        if (!animator || !animator.isActiveAndEnabled || !animator.isInitialized)
        {
            checkedLayout = Ready = false;
            return false;
        }
        if (checkedLayout && controller == animator.runtimeAnimatorController) return Ready;
        controller = animator.runtimeAnimatorController;
        checkedLayout = true;
        Ready = false;
        if (!controller || animator.layerCount != CharacterMotionLayers.Count)
        {
            Debug.LogError("角色动画控制器层数不匹配。", animator);
            return false;
        }
        for (int layer = 0; layer < previous.Length; layer++)
        {
            if (animator.GetLayerName(layer) == CharacterMotionLayers.Name(layer)) continue;
            Debug.LogError($"角色动画第 {layer} 层应为 {CharacterMotionLayers.Name(layer)}。", animator);
            return false;
        }
        for (int i = 0; i < hashes.Length; i++)
        {
            var motion = (CharacterMotion)i;
            if (CharacterMotionLayers.Required(motion) && !animator.HasState(CharacterMotionLayers.Layer(motion), hashes[i]))
            {
                Debug.LogError($"角色动画缺少状态 {motion}。", animator);
                return false;
            }
        }
        firstPose = Ready = true;
        Reset();
        return true;
    }

    internal bool Available(CharacterMotion motion) =>
        animator.HasState(CharacterMotionLayers.Layer(motion), hashes[(int)motion]);

    internal float GaitPhase => Mathf.Repeat(animator.GetCurrentAnimatorStateInfo(CharacterMotionLayers.Gait).normalizedTime, 1f);

    // 层从下往上覆盖。按剩余份额反算局部权重，保证各动作最终占比与模块提交的相同。
    internal void Submit(in MovementPose pose)
    {
        float belowTurn = 1f - pose.Turn.Weight;
        float belowStop = belowTurn - pose.Stop.Weight;
        SetWeight(CharacterMotionLayers.Gait, Relative(pose.GaitWeight, belowStop));
        SetWeight(CharacterMotionLayers.Stop, Relative(pose.Stop.Weight, belowTurn));
        SetWeight(CharacterMotionLayers.Turn, pose.Turn.Weight);
        if (pose.GaitWeight > 0f)
        {
            SetGait(pose.Gait);
            if (pose.Entry.HasValue)
                Submit(new AnimationPlaybackRequest(CharacterMotion.Locomotion, entry: pose.Entry.Value), true);
        }
        if (pose.Stop.Weight > 0f) Submit(pose.Stop.Request);
        if (pose.Turn.Weight > 0f) Submit(pose.Turn.Request);
    }

    private static float Relative(float weight, float remaining) =>
        remaining > 0f ? Mathf.Clamp01(weight / remaining) : 0f;

    private void SetWeight(int layer, float weight)
    {
        if (weights[layer] == weight) return;
        animator.SetLayerWeight(layer, weight);
        weights[layer] = weight;
    }

    // 全身动作直接接管时，不能让不可见的待机姿势通过基础层的长过渡重新露出。
    internal bool ClearMovement()
    {
        bool covered = false;
        for (int i = CharacterMotionLayers.Gait; i <= CharacterMotionLayers.Turn; i++)
        {
            covered |= weights[i] > 0f;
            SetWeight(i, 0f);
        }
        return covered;
    }

    // 只更新混合树参数，保持循环相位和上身速度独立。
    private void SetGait(in GaitBlend blend)
    {
        animator.SetFloat(MoveX, blend.Direction.x);
        animator.SetFloat(MoveZ, blend.Direction.y);
        animator.SetFloat(RunWeight, blend.Run);
        animator.SetFloat(ArcWeight, blend.Arc);
        animator.SetFloat(GaitSpeed, blend.Speed);
    }

    // 死亡交接时才读取基础层状态。
    internal BaseLayerSample ReadBase()
    {
        var source = animator.GetCurrentAnimatorStateInfo(Base);
        bool fading = animator.IsInTransition(Base);
        var next = fading ? animator.GetNextAnimatorStateInfo(Base) : default;
        return new BaseLayerSample(MotionOf(source.fullPathHash), source.normalizedTime,
            fading ? MotionOf(next.fullPathHash) : default, next.normalizedTime, fading);
    }

    // 未识别的控制器状态没有公共相位。
    private CharacterMotion MotionOf(int hash) => (CharacterMotion)System.Array.IndexOf(hashes, hash);

    // 硬中断即使发生在动画求值后也可撤销权重，无需记录未实际切换的片段。
    internal void SetParameters(in AnimationPlaybackRequest request) =>
        SetParameters(request, CharacterMotionLayers.Layer(request.Motion));

    private void SetParameters(in AnimationPlaybackRequest request, int layer)
    {
        if (request.TimeParameter.HasValue)
            animator.SetFloat(request.TimeParameter.Value, request.Sample);
        if (layer == Upper) SetWeight(Upper, request.Weight);
    }

    // 连续参数不重启片段，同名动作的不同实例允许重新播放。
    internal void Submit(in AnimationPlaybackRequest request, bool force = false)
    {
        int layer = CharacterMotionLayers.Layer(request.Motion);
        SetParameters(request, layer);
        if (!force && previous[layer] == request.Motion && sequences[layer] == request.Sequence) return;

        float fade = Mathf.Max(0f, request.Fade);
        previous[layer] = request.Motion;
        sequences[layer] = request.Sequence;
        int hash = hashes[(int)request.Motion];
        if (fade > 0f)
            animator.CrossFadeInFixedTime(hash, fade, layer, request.OffsetSeconds);
        else
            animator.Play(hash, layer, request.Entry);
    }

    // 控制器失效期间禁止向旧图提交指令。
    internal bool CanSubmit => Ready && animator && animator.isActiveAndEnabled &&
        animator.isInitialized && animator.runtimeAnimatorController == controller;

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
        animator.SetFloat(CharacterMotionLayers.StopTime, 0f);
        animator.SetFloat(CharacterMotionLayers.TurnTime, 0f);
        animator.SetFloat(RifleRaiseMotion.TimeParameter, 0f);
        for (int layer = 0; layer < previous.Length; layer++)
        {
            previous[layer] = CharacterMotionLayers.Default(layer);
            sequences[layer] = uint.MaxValue;
            weights[layer] = 0f;
            if (layer != Base) animator.SetLayerWeight(layer, 0f);
        }
        Submit(new AnimationPlaybackRequest(CharacterMotion.Idle), true);
    }
}
