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
    private PoseDemand allowed = PoseDemand.Standing;
    private float feetWeight = 1f, bodyWeight = 1f, handWeight = 1f;

    // 保存命中侧与局部方向，在原有运动姿势上生成一次骨骼反应。
    internal void Hit(in ReactionDemand reaction)
    {
        region = reaction.Region;
        hitStarted = Time.timeAsDouble;
        hitLength = reaction.Heavy ? 0.3f : 0.16f;
        loosenGrip = reaction.Heavy;
        Vector3 direction = reaction.Direction;
        float side = Mathf.Clamp(reaction.Lateral * 4f, -1f, 1f);
        impulse = new Vector3(direction.z - direction.y * 0.3f, -side * 0.55f * direction.z,
            -direction.x + side * 0.25f) * (reaction.Heavy ? 18f : 7f);
    }

    // 全身动作或停用时撤回还未衰减完的上身偏移。
    private void ClearHit() => hitLength = 0f;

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

    // 独立撤回各项约束，禁止受击反应时不保留先前的局部冲量。
    internal void Set(PoseDemand demand)
    {
        allowed = demand;
        if ((allowed & PoseDemand.Reaction) == 0) ClearHit();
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
        if (grounding)
        {
            if (feetWeight <= 0f) singlePoint = false;
            grounding.SetInfluence(feetWeight, singlePoint);
        }

        float time = hitLength > 0f ? Mathf.Clamp01((float)(Time.timeAsDouble - hitStarted) / hitLength) : 1f;
        float strength = (allowed & PoseDemand.Reaction) == 0 ? 0f :
            Mathf.Min(1f, time * 9f) * (1f - Mathf.SmoothStep(0f, 1f, time));
        Vector3 offset = impulse * strength;
        bool leg = region == HitRegion.LeftLeg || region == HitRegion.RightLeg;
        bool left = region == HitRegion.LeftArm, right = region == HitRegion.RightArm;
        pelvis.Apply(bodyWeight, leg ? offset : Vector3.zero);
        torso.Apply(bodyWeight, leg || left || right ? offset * 0.35f : offset);
        leftShoulder.Apply(bodyWeight, left ? offset : Vector3.zero);
        rightShoulder.Apply(bodyWeight, right ? offset : Vector3.zero);
        float release = loosenGrip ? strength * 0.9f : 0f;
        if (weaponMount)
            weaponMount.SetPoseInfluence(handWeight, handWeight > 0f ? shoulder : 0f,
                right ? 1f : 1f - release, right ? 1f - release : 1f);
    }

    // 同步撤回失效的姿态和残留偏移，不额外推进本帧时间。
    internal void Interrupt(PoseDemand demand)
    {
        if (weaponMount) weaponMount.ClearKick();
        Set(demand);
        Apply(0f, 0f, 1f);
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
