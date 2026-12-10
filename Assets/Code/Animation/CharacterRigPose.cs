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
        pelvis.Apply(weight);
        torso.Apply(weight);
        leftShoulder.Apply(weight);
        rightShoulder.Apply(weight);
        if (weaponMount)
            weaponMount.SetPoseInfluence(weight, aimWeight);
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
        internal void Apply(float influence)
        {
            if (!constraint)
                return;

            constraint.data.position = position;
            constraint.data.rotation = rotation;
            constraint.weight = (position == Vector3.zero && rotation == Vector3.zero)
                ? 0f : weight * influence;
        }
    }
}
