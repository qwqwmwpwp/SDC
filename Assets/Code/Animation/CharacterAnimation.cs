using UnityEngine;

// 用基础层衔接全身动作，用带遮罩的上身层独立控制瞄准。
internal sealed class CharacterAnimation
{
    private const int Base = CharacterMotionLayers.Base, Upper = CharacterMotionLayers.Upper;
    private readonly Animator animator;
    private readonly GroundGaitSelector ground;
    private readonly BaseLayerPlayback basePlayback;
    private readonly ForwardRunStop stop;
    private readonly ForwardRunTurn turn;
    private readonly CharacterRigPose pose;
    private readonly int[] hashes = new int[CharacterMotionLayers.MotionCount];
    private static readonly int RaiseTime = Animator.StringToHash(RifleRaiseMotion.TimeParameter);
    private CharacterMotion upperMotion = CharacterMotion.Aim;
    private float raisePhase, rigWeight = 1f;
    internal bool IsShouldered => ready && animator.isActiveAndEnabled && raisePhase >= RifleRaiseMotion.ContactPhase;
    private bool checkedLayout, ready;

    // 缓存状态完整路径与起步相位，模型位移仍交给刚体。
    internal CharacterAnimation(Animator animator, CharacterAnimationSet settings, float[] durations, float startPhase,
        float rightContactPhase, RunStopTiming[] stopTimings, RunTurnTiming[] turnTimings, CharacterRigPose pose)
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
        turn = new ForwardRunTurn(turnTimings, settings);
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
    internal void Apply(CharacterIntent intent, MotionSnapshot motion, Vector3 forward, float dt, float fadeTime, float turnTime, float resistance)
    {
        bool firstPose = !ready;
        if (!BindController())
        {
            turn.Reset();
            return;
        }
        if (intent.Base.Action == CharacterAction.Knockdown || intent.Base.Action == CharacterAction.Death)
        {
            var body = intent.Base;
            if (basePlayback.Requested != body.BodyMotion)
            {
                turn.Reset();
                stop.Reset();
                ground.ResetAfterTurn(false);
            }
            basePlayback.Update(body.BodyMotion, firstPose ? 0f : fadeTime, 0f, 0f, false, body.Elapsed, body.Duration);
            raisePhase = rigWeight = 0f;
            animator.SetLayerWeight(Upper, 0f);
            pose?.Apply(0f, 0f);
            return;
        }
        float targetSpeed = intent.Motion.Velocity.magnitude;
        bool wasTurning = turn.IsPlaying;
        var special = turn.Select(intent, motion, forward, basePlayback, dt);
        if (wasTurning != turn.IsPlaying)
            ground.ResetAfterTurn(special == CharacterMotion.RunForward);
        var target = special ?? SelectGroundMotion(intent, motion, targetSpeed, dt, turnTime, resistance);
        basePlayback.Update(target, fadeTime, stop.NormalizedTime, turn.NormalizedTime, targetSpeed > 0f);
        bool releasesWeapon = intent.UsesFullBody && intent.Base.Action != CharacterAction.Attack;
        float step = fadeTime > 0f ? dt / fadeTime : 1f;
        rigWeight = releasesWeapon ? 0f : Mathf.MoveTowards(rigWeight, 1f, step);
        raisePhase = releasesWeapon ? 0f : Mathf.MoveTowards(raisePhase, intent.IsAiming ? 1f : 0f,
            dt / RifleRaiseMotion.Duration);
        ApplyWeaponPose();
    }

    // 抬起和放下共用同一采样进度，片尾接回抵肩待机。
    private void ApplyWeaponPose()
    {
        var next = raisePhase >= 1f ? CharacterMotion.Aim : CharacterMotion.RifleRaise;
        animator.SetFloat(RaiseTime, raisePhase);
        if (next != upperMotion)
        {
            AnimationPlaybackCommand.Observe(animator, Upper, next, upperMotion, false, 0f, 0f, 0f);
            animator.Play(hashes[(int)next], Upper, 0f);
            upperMotion = next;
        }
        float shoulder = RifleRaiseMotion.ShoulderWeight(raisePhase);
        animator.SetLayerWeight(Upper, shoulder);
        pose?.Apply(rigWeight, shoulder);
    }

    // 换装和硬中断撤销本角色的抬枪进度以及尚在回落的模型后坐。
    internal void ResetWeaponPose()
    {
        raisePhase = 0f;
        if (pose?.WeaponMount) pose.WeaponMount.ClearKick();
        if (ready && animator && animator.isActiveAndEnabled)
        {
            animator.SetLayerWeight(Upper, 0f);
            animator.SetFloat(RaiseTime, 0f);
        }
    }

    // 在普通地面移动时选择循环步态，并处理松键停步。
    private CharacterMotion SelectGroundMotion(CharacterIntent intent, MotionSnapshot motion, float targetSpeed,
        float dt, float turnTime, float resistance)
    {
        var gait = ground.Select(motion, targetSpeed, dt, turnTime);
        return stop.Select(basePlayback, gait, motion, targetSpeed > 0f, intent.UsesFullBody, resistance, dt);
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
        turn.Reset();
        ResetWeaponPose();
        pose?.Apply(0f, 0f);
        if (ready && animator && animator.isActiveAndEnabled && animator.isInitialized)
            ResetLayers();
    }
}
