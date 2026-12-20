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
    private PoseDemand allowed = PoseDemand.Standing;
    private float feetWeight = 1f, bodyWeight = 1f, handWeight = 1f;

    // 命中时一次确定受影响的部位，身体和握力共用同一次衰减。
    internal void Hit(in ReactionDemand reaction)
    {
        if ((allowed & PoseDemand.Reaction) != 0) hit = new HitPose(reaction);
    }

    // 远处保留真实枪轴、腕部和双脚支撑，只省去指节覆盖与鞋底补采。本地和无镜头时始终用完整精度。
    internal void SelectDetail(Vector3 position, Vector3? observer)
    {
        float near = Mathf.Max(0f, fullDetailDistance);
        float limit = distant ? near : Mathf.Max(near, simpleDetailDistance);
        distant = observer.HasValue && (observer.Value - position).sqrMagnitude > limit * limit;
    }

    // 独立撤回各项约束，禁止受击反应时不保留先前的局部冲量。
    internal void Set(PoseDemand demand)
    {
        allowed = demand;
        if ((allowed & (PoseDemand.Feet | PoseDemand.Hands)) == 0) distant = false;
        if ((allowed & PoseDemand.Reaction) == 0) hit = default;
    }

    // 关闭立即生效，各部位从自己的当前权重逐帧恢复。
    private float Influence(PoseDemand part, float current, float step) =>
        (allowed & part) == 0 ? 0f : Mathf.MoveTowards(current, 1f, step);

    // 在同一帧提交脚部采样、基础补偿和双手目标，受击只叠加到指定部位。
    internal void Apply(float shoulder, float dt, float fade)
    {
        float step = fade > 0f ? dt / fade : 1f;
        feetWeight = Influence(PoseDemand.Feet, feetWeight, step);
        bodyWeight = Influence(PoseDemand.Body, bodyWeight, step);
        handWeight = Influence(PoseDemand.Hands, handWeight, step);
        if (grounding) grounding.SetInfluence(feetWeight, distant);

        float strength = hit.Strength();
        pelvis.Apply(bodyWeight, hit.Pelvis * strength);
        torso.Apply(bodyWeight, hit.Torso * strength);
        leftShoulder.Apply(bodyWeight, hit.LeftShoulder * strength);
        rightShoulder.Apply(bodyWeight, hit.RightShoulder * strength);
        if (weaponMount)
            weaponMount.SetPoseInfluence(handWeight, shoulder,
                1f - hit.LeftRelease * strength, 1f - hit.RightRelease * strength, !distant);
    }

    // 同步撤回失效的姿态和残留偏移，不额外推进本帧时间。
    internal void Interrupt(PoseDemand demand)
    {
        if (weaponMount) weaponMount.ClearKick();
        Set(demand);
        Apply(0f, 0f, 1f);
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
