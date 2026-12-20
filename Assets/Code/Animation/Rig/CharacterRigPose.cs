using System;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using UnityEngine.Serialization;

// 保存角色当前的姿态请求及其预制体绑定，由动画系统在模型求值前统一提交。
[Serializable]
public sealed class CharacterRigPose
{
    [SerializeField] private FootGroundingConstraint grounding;
    [FormerlySerializedAs("fullFootDistance")]
    [SerializeField, Min(0f)] private float fullDetailDistance = 15f;
    [FormerlySerializedAs("simpleFootDistance")]
    [SerializeField, Min(0f)] private float simpleDetailDistance = 20f;
    private bool distant;
    [SerializeField] private CharacterWeaponMount weaponMount;
    public CharacterWeaponMount WeaponMount => weaponMount;
    public bool NeedsAimPoint => weaponMount && weaponMount.NeedsAimPoint;
    public BoneOffset pelvis = new BoneOffset();
    public BoneOffset torso = new BoneOffset();
    public BoneOffset leftShoulder = new BoneOffset();
    public BoneOffset rightShoulder = new BoneOffset();
    private HitPose hit;
    private float influence = 1f;

    // 远处保留真实枪轴、腕部和双脚支撑，只省去指节覆盖与鞋底补采。本地和无镜头时始终用完整精度。
    internal void SelectDetail(Vector3 position, Vector3? observer)
    {
        float near = Mathf.Max(0f, fullDetailDistance);
        float limit = distant ? near : Mathf.Max(near, simpleDetailDistance);
        distant = observer.HasValue && (observer.Value - position).sqrMagnitude > limit * limit;
    }

    // 站立约束一起恢复，全身动作立即撤回。受击只影响指定部位，双手仍按各自握力修正。
    internal void Apply(bool standing, float shoulder, float dt, float fade, ReactionDemand? reaction = null)
    {
        if (!standing)
        {
            distant = false;
            hit = default;
            influence = 0f;
        }
        else
        {
            if (reaction.HasValue) hit = new HitPose(reaction.Value);
            influence = fade > 0f ? Mathf.MoveTowards(influence, 1f, dt / fade) : 1f;
        }

        if (grounding) grounding.SetInfluence(influence, distant);
        float strength = hit.Strength();
        pelvis.Apply(influence, hit.Pelvis * strength);
        torso.Apply(influence, hit.Torso * strength);
        leftShoulder.Apply(influence, hit.LeftShoulder * strength);
        rightShoulder.Apply(influence, hit.RightShoulder * strength);
        if (weaponMount)
            weaponMount.SetPoseInfluence(influence, shoulder,
                1f - hit.LeftRelease * strength, 1f - hit.RightRelease * strength, !distant);
    }

    internal void Interrupt()
    {
        if (weaponMount) weaponMount.ClearKick();
        Apply(false, 0f, 0f, 0f);
    }

    private readonly struct HitPose
    {
        private readonly double start;
        private readonly float duration;
        internal readonly Vector3 Pelvis, Torso, LeftShoulder, RightShoulder;
        internal readonly float LeftRelease, RightRelease;

        internal HitPose(in ReactionDemand reaction)
        {
            start = Time.timeAsDouble;
            duration = reaction.Heavy ? 0.3f : 0.16f;
            Vector3 direction = reaction.Direction;
            float side = Mathf.Clamp(reaction.Lateral * 4f, -1f, 1f);
            Vector3 impulse = new Vector3(direction.z - direction.y * 0.3f, -side * 0.55f * direction.z,
                -direction.x + side * 0.25f) * (reaction.Heavy ? 18f : 7f);
            bool leg = reaction.Region == HitRegion.LeftLeg || reaction.Region == HitRegion.RightLeg;
            bool left = reaction.Region == HitRegion.LeftArm, right = reaction.Region == HitRegion.RightArm;
            Pelvis = leg ? impulse : Vector3.zero;
            Torso = leg || left || right ? impulse * 0.35f : impulse;
            LeftShoulder = left ? impulse : Vector3.zero;
            RightShoulder = right ? impulse : Vector3.zero;
            // 重击时优先保留主握把，只有右臂中弹才松开右手。
            LeftRelease = reaction.Heavy && !right ? 0.9f : 0f;
            RightRelease = reaction.Heavy && right ? 0.9f : 0f;
        }

        internal float Strength()
        {
            if (duration <= 0f) return 0f;
            float time = (float)(Time.timeAsDouble - start) / duration;
            return time >= 1f ? 0f : Mathf.Clamp01(time * 9f) * (1f - Mathf.SmoothStep(0f, 1f, time));
        }
    }

    // 在本帧动画给出的骨骼姿势上叠加局部位移和旋转。
    [Serializable]
    public sealed class BoneOffset
    {
        [SerializeField] private OverrideTransform constraint;
        public Vector3 position; // 骨骼自身轴向，单位沿用模型骨骼的局部长度。
        public Vector3 rotation; // 骨骼自身轴向的欧拉角，单位为度。
        [Range(0f, 1f)] public float weight = 1f;

        // 把补偿量提交给 Pivot 空间的约束，零偏移直接沿用输入动画。
        internal void Apply(float influence, Vector3 reaction)
        {
            if (!constraint)
                return;

            constraint.data.position = position * influence;
            Vector3 offset = rotation * influence + reaction;
            constraint.data.rotation = offset;
            constraint.weight = (constraint.data.position == Vector3.zero && offset == Vector3.zero) ? 0f : weight;
        }
    }
}
