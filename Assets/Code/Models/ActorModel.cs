using UnityEngine;
using UnityEngine.Rendering;

// 独立的表现根，资源不持有角色逻辑。挂载时才接入实际生命和移动胶囊。
[DisallowMultipleComponent]
public sealed class ActorModel : MonoBehaviour
{
    [SerializeField] private Animator modelAnimator;
    [SerializeField, HideInInspector] private CharacterAppearance appearance;
    [SerializeField] private CharacterAnimationSet gaitSettings;
    [SerializeField] private CharacterRigPose rigPose;
    [SerializeField] private CharacterRagdoll ragdoll;
    private Quaternion restRotation;
    private Vector3 restOffset;
    private bool displaced;
    private Renderer[] renderers;
    private ShadowCastingMode[] shadows;

    public CharacterAppearance Appearance => appearance;
    public CharacterWeaponMount Mount => rigPose.WeaponMount;
    internal bool Released { get; private set; }
    internal Vector3 Pelvis => ragdoll.Position;
    internal void ResetSampling() => ragdoll.DiscardPreviousPose();
    internal void SamplePose() => ragdoll.Sample(transform.position, false, default);
    internal CharacterAnimation Animate() => new CharacterAnimation(modelAnimator, gaitSettings, rigPose);

    internal void ReleaseBones(Vector3 finalVelocity)
    {
        ragdoll.Sample(transform.position, true, finalVelocity);
        CharacterAnimation.ReleaseBones(modelAnimator);
        ragdoll.Activate();
        Released = ragdoll.Ready;
    }

    internal void Bind(CharacterHealth health, CapsuleCollider capsule)
    {
        restRotation = transform.localRotation;
        restOffset = transform.localPosition;
        rigPose.BindCapsule(capsule);
        if (!health.IsDead) ragdoll.Bind(health.transform);
        foreach (var hit in GetComponentsInChildren<CharacterHurtbox>(true)) hit.Bind(health);
    }

    // 替代体与正式外形只有一个参与射线。隐藏期间 Animator 继续求值，避免切换瞬间暴露绑定姿势。
    internal void Show(bool shown)
    {
        foreach (var mesh in GetComponentsInChildren<Renderer>(true)) mesh.forceRenderingOff = !shown;
        foreach (var hit in GetComponentsInChildren<CharacterHurtbox>(true)) hit.enabled = shown;
    }

    // 初次见到已死亡角色时定格在卧地姿势，不重放死亡起势或启用碰撞。
    internal void ShowCorpse(bool faceDown)
    {
        foreach (var shape in GetComponentsInChildren<Collider>(true)) shape.enabled = false;
        var animator = modelAnimator;
        rigPose.Interrupt();
        var playback = new AnimationPlayback(animator);
        animator.Update(0f);
        if (playback.Bind(out _))
        {
            playback.PlayBase(faceDown ? CharacterMotion.KnockdownFront : CharacterMotion.KnockdownBack, 0f, 1f, 1f);
            animator.Update(0f);
        }
        CharacterAnimation.ReleaseBones(animator);
    }

    // 房主观看客机的插值仅作用在模型。控制交接后恢复预制体相对旋转，不能清零模型轴向。
    internal void Place(Pose? display)
    {
        if (display is Pose pose)
        {
            transform.SetPositionAndRotation(pose.position + pose.rotation * restOffset, pose.rotation * restRotation);
            displaced = true;
        }
        else if (displaced)
        {
            transform.SetLocalPositionAndRotation(restOffset, restRotation);
            displaced = false;
        }
    }

    // 精度切换时同步装饰和投影，受击触发器始终跟随骨骼。
    internal void SetDetail(float distanceSquared)
    {
        if (!rigPose.TryChangeDetail(distanceSquared)) return;
        modelAnimator.GetComponent<CharacterAppearance>().SetDetailed(!rigPose.Reduced);
        if (renderers == null)
        {
            renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            shadows = new ShadowCastingMode[renderers.Length];
            for (int i = 0; i < renderers.Length; i++) shadows[i] = renderers[i].shadowCastingMode;
        }
        for (int i = 0; i < renderers.Length; i++)
            if (renderers[i]) renderers[i].shadowCastingMode = rigPose.Reduced ? ShadowCastingMode.Off : shadows[i];
    }
}
