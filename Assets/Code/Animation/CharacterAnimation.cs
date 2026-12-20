using UnityEngine;

// 按已组合的动画需求分发基础动作和约束，各模块通过同一个播放器提交。
internal sealed class CharacterAnimation
{
    private readonly AnimationPlayback playback;
    private readonly LocomotionAnimation locomotion;
    private readonly CharacterRigPose pose;
    private readonly CharacterAnimationDemand changes = new CharacterAnimationDemand();
    private DeathAnimation death;
    private int submittedFrame = -1;
    internal bool Presented => submittedFrame == Time.frameCount && playback.CanSubmit;

    // 模块按角色实例持有运行历史，共用只读标定与地面相位。
    internal CharacterAnimation(Animator animator, CharacterAnimationSet settings,
        float startPhase, float rightContactPhase, RunStopTiming[] stops, RunTurnTiming[] turns, CharacterRigPose pose)
    {
        this.pose = pose;
        playback = new AnimationPlayback(animator);
        var phase = new GaitPhase(startPhase, rightContactPhase, animator.GetComponent<FootSupportChannels>(), settings);
        locomotion = new LocomotionAnimation(playback, settings, phase, stops, turns);
    }

    // 接管需求差异与重绑同步，始终从角色的同一份逻辑进度采样上身。
    internal void Apply(in AnimationDemand demand, in AnimationFrame frame, CharacterPoseState state,
        ReactionDemand? reaction, Vector3 position, bool local)
    {
        if (reaction.HasValue) changes.React(reaction.Value);
        var dirty = changes.Compare(demand, out var constraints);
        if ((constraints & (PoseDemand.Feet | PoseDemand.Hands)) != 0)
            pose.SelectDetail(position, local ? null : ObservationView.ReadPosition());
        if (state.Interrupted && pose.WeaponMount) pose.WeaponMount.ClearKick();
        if (!playback.Bind(out bool firstPose))
        {
            changes.Complete(demand, false);
            return;
        }
        if (firstPose) dirty = AnimationChanges.All;
        if ((dirty & AnimationChanges.Base) != 0) locomotion.Reset();
        if ((dirty & AnimationChanges.Pose) != 0) pose.Set(constraints);
        if (changes.Reaction.HasValue) pose.Hit(changes.Reaction.Value);

        if (demand.Progress.Stage == BodyStage.Standing)
        {
            // 首次绑定已定位到待机，站立期间只需在退出全身动作时恢复基础层。
            if (!firstPose && (dirty & AnimationChanges.Base) != 0)
                playback.Submit(new AnimationPlaybackRequest(CharacterMotion.Idle, frame.Fade));
            playback.Submit(locomotion.Select(frame));
        }
        else
        {
            bool covered = playback.ClearMovement();
            playback.Submit(FullBodyAnimation.Request(demand.Progress, firstPose || covered ? 0f : frame.Fade));
        }
        var overlay = AimAnimation.Sample(state.Phase);
        playback.Submit(overlay);
        pose.Apply(overlay.Weight, frame.Delta, firstPose ? 0f : frame.Fade);
        changes.Complete(demand, true);
        submittedFrame = Time.frameCount;
    }

    // 一次接收死亡前的身体观测，不把片段、时钟或朝向选择传回行为。
    internal void BeginDeath(Vector3 direction, BodyStage previous, bool supported, Vector3 velocity, float fade)
    {
        pose.Interrupt(PoseDemand.None);
        locomotion.Reset();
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

    // 停用后撤销全部姿态，重启时由完整行为需求恢复。
    internal void Reset()
    {
        pose.Interrupt(PoseDemand.None);
        playback.Reset();
    }
}
