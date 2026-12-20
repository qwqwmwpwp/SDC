using UnityEngine;

// 按已组合的动画需求分发基础动作和约束，各模块通过同一个播放器提交。
internal sealed class CharacterAnimation
{
    private readonly AnimationPlayback playback;
    private readonly LocomotionAnimation locomotion;
    private readonly CharacterRigPose pose;
    private (CharacterMotion motion, uint sequence) body;
    private ReactionDemand? pendingHit;
    private DeathAnimation death;
    private int submittedFrame = -1;
    internal bool Presented => submittedFrame == Time.frameCount && playback.CanSubmit;

    // 模块按角色实例持有运行历史，共用只读标定与地面相位。
    internal CharacterAnimation(Animator animator, CharacterAnimationSet settings,
        float startPhase, float rightContactPhase, RunStopTiming[] stops, RunTurnTiming[] turns, CharacterRigPose pose)
    {
        this.pose = pose;
        playback = new AnimationPlayback(animator);
        var phase = new GaitPhase(startPhase, rightContactPhase, animator.GetComponent<FootSupportChannels>(), settings, playback);
        locomotion = new LocomotionAnimation(playback, settings, phase, stops, turns);
    }

    // 绑定失败时保留尚未显示的局部受击。全身动作接管后不补播旧受击。
    internal void Apply(in BodyProgress progress, in AnimationFrame frame, CharacterPoseState state,
        ReactionDemand? reaction, Vector3 position, bool local)
    {
        bool standing = progress.Stage == BodyStage.Standing;
        pendingHit = standing ? reaction ?? pendingHit : null;
        if (state.Interrupted && pose.WeaponMount) pose.WeaponMount.ClearKick();
        if (!playback.Bind(out bool firstPose)) return;

        float fade = firstPose ? 0f : frame.Fade;
        if (firstPose) locomotion.Reset();
        if (standing)
        {
            pose.SelectDetail(position, local ? null : ObservationView.ReadPosition());
            if (body.motion != CharacterMotion.Idle && !firstPose)
            {
                locomotion.Reset();
                playback.PlayBase(CharacterMotion.Idle, fade);
            }
            body = default;
            playback.Submit(locomotion.Select(frame));
        }
        else
        {
            // 倒下和卧地共用同一片段。仅重绑、换片或新一轮击倒时重新定位。
            var motion = CharacterMotionLayers.BodyAt(InjuryMotionTiming.Slot(progress.Stage, progress.FaceDown));
            if (firstPose || body != (motion, progress.Sequence))
            {
                playback.PlayBase(motion, locomotion.BeginFullBody(fade), progress.Elapsed, progress.Duration);
                body = (motion, progress.Sequence);
            }
            locomotion.FadeMovement(frame.Delta);
        }

        float shoulder = RifleRaiseMotion.ShoulderWeight(state.Phase);
        var upper = state.Phase >= 1f ? CharacterMotion.Aim : CharacterMotion.RifleRaise;
        playback.SubmitUpper(upper, state.Phase, shoulder);
        pose.Apply(standing, shoulder, frame.Delta, fade, pendingHit);
        pendingHit = null;
        submittedFrame = Time.frameCount;
    }

    // 一次接收死亡前的身体观测，不把片段、时钟或朝向选择传回行为。
    internal void BeginDeath(Vector3 direction, BodyStage previous, bool supported, Vector3 velocity, float fade)
    {
        pose.Interrupt();
        death = new DeathAnimation(playback, locomotion, direction, previous, supported, velocity, fade);
    }

    internal void AdvanceDeath(float delta)
    {
        if (death != null && death.HasIntro && playback.CanSubmit) locomotion.FadeMovement(delta);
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
        pose.Interrupt();
        playback.Reset();
    }
}
