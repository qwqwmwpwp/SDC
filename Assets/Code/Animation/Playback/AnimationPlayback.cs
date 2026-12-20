using UnityEngine;

// 保存一次读取的基础层混合信息，供步态算法解析跨周期相位。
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
    private readonly CharacterMotion[] previous = { CharacterMotion.Idle, CharacterMotion.Aim };
    private readonly uint[] sequences = new uint[2];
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
        if (!controller || animator.layerCount != 2 ||
            animator.GetLayerIndex(CharacterMotionLayers.BaseName) != Base ||
            animator.GetLayerIndex(CharacterMotionLayers.UpperName) != Upper)
        {
            Debug.LogError("角色控制器需要 Base Layer 和 Upper Body 两层。", animator);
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

    // 可选的停步和掉头状态缺失时继续使用基础混合。
    internal bool Available(CharacterMotion motion) => animator.HasState(Base, hashes[(int)motion]);

    // 只更新混合树参数，保持循环相位和上身速度独立。
    internal void SetGait(in GaitBlend blend)
    {
        animator.SetFloat(MoveX, blend.Direction.x);
        animator.SetFloat(MoveZ, blend.Direction.y);
        animator.SetFloat(RunWeight, blend.Run);
        animator.SetFloat(ArcWeight, blend.Arc);
        animator.SetFloat(GaitSpeed, blend.Speed);
    }

    // 选脚或死亡交接时才读取基础层状态。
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
    internal void SetParameters(in AnimationPlaybackRequest request)
    {
        if (request.TimeParameter.HasValue)
            animator.SetFloat(request.TimeParameter.Value, request.Sample);
        if (CharacterMotionLayers.Layer(request.Motion) == Upper)
            animator.SetLayerWeight(Upper, request.Weight);
    }

    // 连续参数不重启片段，同名动作的不同实例允许重新播放。
    internal void Submit(in AnimationPlaybackRequest request, bool force = false)
    {
        SetParameters(request);
        int layer = CharacterMotionLayers.Layer(request.Motion);
        if (!force && previous[layer] == request.Motion && sequences[layer] == request.Sequence) return;

        float fade = Mathf.Max(0f, request.Fade);
        AnimationPlaybackCommand.Observe(animator, layer, request.Motion, previous[layer],
            fade > 0f, fade, request.Entry, request.OffsetSeconds);
        previous[layer] = request.Motion;
        sequences[layer] = request.Sequence;
        int hash = hashes[(int)request.Motion];
        // 混合树周期随当前权重变化，按归一化相位进树，避免依赖单片段秒数缓存。
        if (fade > 0f && request.Motion == CharacterMotion.Locomotion)
        {
            float sourceLength = animator.GetCurrentAnimatorStateInfo(layer).length;
            animator.CrossFade(hash, fade / Mathf.Max(0.01f, sourceLength), layer, request.Entry);
        }
        else if (fade > 0f)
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
        if (!CanSubmit || !animator.HasState(Base, hashes[(int)motion])) return false;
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
        animator.SetLayerWeight(Upper, 0f);
        previous[Upper] = CharacterMotion.Aim;
        sequences[Upper] = 0;
        Submit(new AnimationPlaybackRequest(CharacterMotion.Idle), true);
    }
}
