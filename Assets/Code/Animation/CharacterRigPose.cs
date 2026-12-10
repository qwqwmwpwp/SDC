using System;
using UnityEngine;
using UnityEngine.Animations.Rigging;

// 保存角色当前的姿态请求及其预制体绑定，由动画系统在模型求值前统一提交。
[Serializable]
public sealed class CharacterRigPose
{
    [SerializeField] private FootGroundingConstraint grounding;
    [SerializeField, Min(0f)] private float fullFootDistance = 15f; // 回到完整鞋底采样的距离（米）。
    [SerializeField, Min(0f)] private float simpleFootDistance = 20f; // 进入单点采样的距离（米）。
    private bool singlePoint;
    [SerializeField] private CharacterWeaponMount weaponMount;
    public CharacterWeaponMount WeaponMount => weaponMount;
    public bool NeedsAimPoint => weaponMount && weaponMount.NeedsAimPoint;
    public BoneOffset pelvis = new BoneOffset();
    public BoneOffset torso = new BoneOffset();
    public BoneOffset leftShoulder = new BoneOffset();
    public BoneOffset rightShoulder = new BoneOffset();
    private HitRegion region;
    private Vector3 impulse;
    private double hitStarted;
    private float hitLength;
    private bool loosenGrip;

    // 保存命中侧与局部方向，在原有运动姿势上生成一次骨骼反应。
    internal void Hit(HitRegion part, Vector3 direction, float lateral, bool heavy)
    {
        region = part;
        hitStarted = Time.timeAsDouble;
        hitLength = heavy ? 0.3f : 0.16f;
        loosenGrip = heavy;
        float side = Mathf.Clamp(lateral * 4f, -1f, 1f);
        impulse = new Vector3(direction.z - direction.y * 0.3f, -side * 0.55f * direction.z,
            -direction.x + side * 0.25f) * (heavy ? 18f : 7f);
    }

    // 全身动作或停用时撤回还未衰减完的上身偏移。
    internal void ClearHit() => hitLength = 0f;

    // 根据观察距离和上次档位选择鞋底采样精度，本地或无观察位置时采用完整采样。
    internal void SelectFootSampling(Vector3 position, bool locallyControlled, Vector3? observer)
    {
        if (!grounding || locallyControlled || !observer.HasValue)
        {
            singlePoint = false;
            return;
        }
        float near = Mathf.Max(0f, fullFootDistance);
        float limit = singlePoint ? near : Mathf.Max(near, simpleFootDistance);
        singlePoint = (observer.Value - position).sqrMagnitude > limit * limit;
    }

    // 提交各部位输入；骨骼实际由模型 RigBuilder 按四层顺序求解。
    internal void Apply(float weight, float aimWeight)
    {
        if (grounding)
        {
            if (weight <= 0f) singlePoint = false;
            grounding.SetInfluence(weight, singlePoint);
        }
        float time = hitLength > 0f ? Mathf.Clamp01((float)(Time.timeAsDouble - hitStarted) / hitLength) : 1f;
        float strength = Mathf.Min(1f, time * 9f) * (1f - Mathf.SmoothStep(0f, 1f, time));
        Vector3 offset = impulse * strength;
        bool leg = region == HitRegion.LeftLeg || region == HitRegion.RightLeg;
        bool left = region == HitRegion.LeftArm, right = region == HitRegion.RightArm;
        pelvis.Apply(weight, leg ? offset : Vector3.zero);
        torso.Apply(weight, leg || left || right ? offset * 0.35f : offset);
        leftShoulder.Apply(weight, left ? offset : Vector3.zero);
        rightShoulder.Apply(weight, right ? offset : Vector3.zero);
        float release = loosenGrip ? strength * 0.9f : 0f;
        if (weaponMount)
            weaponMount.SetPoseInfluence(weight, aimWeight, right ? 1f : 1f - release, right ? 1f - release : 1f);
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

            constraint.data.position = position;
            Vector3 offset = rotation + reaction;
            constraint.data.rotation = offset;
            constraint.weight = (position == Vector3.zero && offset == Vector3.zero)
                ? 0f : weight * influence;
        }
    }
}
