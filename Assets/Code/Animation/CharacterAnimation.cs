using UnityEngine;

// 用基础层衔接全身动作，用带遮罩的上身层独立控制瞄准。
internal sealed class CharacterAnimation
{
    private const int Base = CharacterMotionLayers.Base, Upper = CharacterMotionLayers.Upper;
    private readonly Animator animator;
    private readonly GroundGaitSelector ground;
    private readonly BaseLayerPlayback basePlayback;
    private readonly ForwardRunStop stop;
    private readonly CharacterRigPose pose;
    private readonly int[] hashes = new int[CharacterMotionLayers.MotionCount];
    private ActionIntent lastUpper;
    private float upperWeight, rigWeight = 1f;
    private bool checkedLayout, ready;

    // 缓存状态完整路径与起步相位，模型位移仍交给刚体。
    internal CharacterAnimation(Animator animator, CharacterAnimationSet settings, float[] durations, float startPhase,
        float rightContactPhase, RunStopTiming[] stopTimings, CharacterRigPose pose)
    {
        this.animator = animator;
        this.pose = pose;
        ground = new GroundGaitSelector(settings);
        if (durations == null || durations.Length != CharacterMotionLayers.GaitCount ||
            System.Array.Exists(durations, value => !(value > 0f)) || !(startPhase >= 0f && startPhase < 1f))
            throw new System.ArgumentException("角色缺少有效的步态时长或起步相位。");
        for (int i = 0; i < hashes.Length; i++)
            hashes[i] = CharacterMotionLayers.StateHash((CharacterMotion)i);
        basePlayback = new BaseLayerPlayback(animator, hashes, durations, startPhase, rightContactPhase);
        stop = new ForwardRunStop(stopTimings);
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

    // 在本帧动画求值前提交基础状态切换、瞄准与整体姿态权重。
    internal void Apply(CharacterIntent intent, MotionSnapshot motion, float dt, float fadeTime, float turnTime, float resistance)
    {
        if (!BindController())
            return;
        bool aiming = !intent.UsesFullBody && intent.Upper.Action == CharacterAction.Aim;
        float targetSpeed = intent.Motion.Velocity.magnitude;
        var gait = ground.Select(motion, targetSpeed, aiming, dt, turnTime);
        bool moving = targetSpeed > 0f;
        var target = stop.Select(basePlayback, gait, motion, moving, intent.UsesFullBody, resistance, dt);
        basePlayback.Update(target, fadeTime, stop.NormalizedTime, moving);
        if (aiming && (lastUpper.Action != intent.Upper.Action || lastUpper.Sequence != intent.Upper.Sequence))
            animator.Play(hashes[(int)CharacterMotion.Aim], Upper, 0f);
        lastUpper = intent.Upper;
        float step = fadeTime > 0f ? dt / fadeTime : 1f;
        upperWeight = intent.UsesFullBody ? 0f : Mathf.MoveTowards(upperWeight, aiming ? 1f : 0f, step);
        rigWeight = intent.UsesFullBody ? 0f : Mathf.MoveTowards(rigWeight, 1f, step);
        animator.SetLayerWeight(Upper, upperWeight);
        pose?.Apply(rigWeight, upperWeight);
    }

    // 仅撤回上身覆盖并让基础层回到待机。
    private void ResetLayers()
    {
        animator.SetLayerWeight(Upper, 0f);
        basePlayback.ResetToIdle();
    }

    // 停用时释放姿态约束和瞄准覆盖。
    internal void Reset()
    {
        pose?.Apply(0f, 0f);
        if (ready && animator && animator.isActiveAndEnabled && animator.isInitialized)
            ResetLayers();
    }
}
