using UnityEngine;

// 在同一个物理快照上冻结地面动画所需的连续参数和本帧过渡设置。
internal readonly struct AnimationFrame
{
    internal readonly MotionSnapshot Motion;
    internal readonly Vector3 Velocity, Forward;
    internal readonly float Speed, Delta, Fade, TurnTime, Resistance;

    // 位移速度使用米每秒，时间参数统一使用秒。
    internal AnimationFrame(MotionSnapshot motion, Vector3 velocity, Vector3 forward,
        float delta, float fade, float turnTime, float resistance)
    {
        Motion = motion;
        Velocity = velocity;
        Forward = forward;
        Speed = velocity.magnitude;
        Delta = delta;
        Fade = fade;
        TurnTime = turnTime;
        Resistance = resistance;
    }
}

// 按已组合的动画需求分发基础动作和约束，各模块通过同一个播放器提交。
internal sealed class CharacterAnimation
{
    private readonly AnimationPlayback playback;
    private readonly FreeLocomotionAnimation free;
    private readonly AimLocomotionAnimation directional;
    private readonly GaitPhase phase;
    private readonly CharacterRigPose pose;
    private readonly CharacterAnimationDemand changes = new CharacterAnimationDemand();
    private DeathAnimation death;
    private int submittedFrame = -1;
    internal bool Presented => submittedFrame == Time.frameCount && playback.CanSubmit;

    // 模块按角色实例持有运行历史，共用只读标定与地面相位。
    internal CharacterAnimation(Animator animator, CharacterAnimationSet settings, float[] durations,
        float startPhase, float rightContactPhase, RunStopTiming[] stops, RunTurnTiming[] turns, CharacterRigPose pose)
    {
        this.pose = pose;
        playback = new AnimationPlayback(animator);
        free = new FreeLocomotionAnimation(settings, stops, turns);
        directional = new AimLocomotionAnimation(settings);
        phase = new GaitPhase(durations, startPhase, rightContactPhase,
            animator.GetComponent<FootSupportChannels>(), turns, playback.ReadBase);
    }

    // 接管需求差异与重绑同步，始终从角色的同一份逻辑进度采样上身。
    internal void Apply(in AnimationDemand demand, in AnimationFrame frame, CharacterPoseState state,
        ReactionDemand? reaction, Vector3 position, bool local)
    {
        if (reaction.HasValue) changes.React(reaction.Value);
        var dirty = changes.Compare(demand, out var constraints);
        if ((constraints & PoseDemand.Feet) != 0)
            pose.SelectFootSampling(position, local, local ? null : ObservationView.ReadPosition());
        if (state.Interrupted && pose.WeaponMount) pose.WeaponMount.ClearKick();
        if (!playback.Bind(out bool firstPose))
        {
            changes.Complete(demand, false);
            return;
        }
        if (firstPose)
        {
            phase.Reset();
            dirty = AnimationChanges.All;
        }
        if ((dirty & AnimationChanges.Pose) != 0) pose.Set(constraints);
        if (changes.Reaction.HasValue) pose.Hit(changes.Reaction.Value);

        var body = SelectBase(demand, frame, (dirty & AnimationChanges.Base) != 0, firstPose);
        var overlay = AimAnimation.Sample(state.Phase);
        playback.Submit(body);
        playback.Submit(overlay);
        pose.Apply(overlay.Weight, frame.Delta, firstPose ? 0f : frame.Fade);
        changes.Complete(demand, true);
        submittedFrame = Time.frameCount;
    }

    // 一次接收死亡前的身体观测，不把片段、时钟或朝向选择传回行为。
    internal void BeginDeath(Vector3 direction, BodyStage previous, bool supported, Vector3 velocity, float fade)
    {
        pose.Interrupt(PoseDemand.None);
        death = new DeathAnimation(playback, direction, previous, supported, velocity, fade);
    }

    internal bool CanReleaseBones(bool supported) => death == null || death.CanRelease(supported);

    // 禁止重绑后再次驱动尸体，也不经 Reset 回到待机姿势。
    internal static void ReleaseBones(Animator animator)
    {
        if (!animator) return;
        animator.keepAnimatorStateOnDisable = true;
        animator.enabled = false;
        if (animator.TryGetComponent<UnityEngine.Animations.Rigging.RigBuilder>(out var rig))
            rig.enabled = false;
    }

    // 仅把运动观测交给当前选定的地面模块，全身片段按行为提供的时钟定位。
    private AnimationPlaybackRequest SelectBase(in AnimationDemand demand, in AnimationFrame frame,
        bool enter, bool firstPose)
    {
        bool moving = frame.Speed > 0f;
        switch (demand.Base)
        {
            case BaseAnimation.FreeLocomotion:
                if (enter) free.Enter();
                var observation = phase.Observe(free.NeedsFoot(moving));
                return phase.Request(free.Select(observation, frame), frame.Fade, moving);
            case BaseAnimation.DirectionalLocomotion:
                if (enter) directional.Enter();
                phase.Observe(false);
                return phase.Request(directional.Select(frame.Motion, frame.Speed, frame.Delta), frame.Fade, moving);
            case BaseAnimation.FullBody:
                if (enter) phase.Reset();
                return FullBodyAnimation.Request(demand.Progress, firstPose ? 0f : frame.Fade);
            default:
                throw new System.ArgumentOutOfRangeException(nameof(demand.Base));
        }
    }

    // 停用后撤销全部姿态，重启时由完整行为需求恢复。
    internal void Reset()
    {
        pose.Interrupt(PoseDemand.None);
        playback.Reset();
    }
}
