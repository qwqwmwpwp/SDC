using System;
using UnityEngine;
using UnityEngine.Animations.Rigging;

// 保存角色当前的姿态请求及其预制体绑定，由动画系统在模型求值前统一提交。
[Serializable]
public sealed class CharacterRigPose
{
    [SerializeField] private FootGroundingConstraint grounding;
    public BoneOffset pelvis = new BoneOffset();
    public BoneOffset torso = new BoneOffset();
    public BoneOffset leftShoulder = new BoneOffset();
    public BoneOffset rightShoulder = new BoneOffset();
    public LimbGoal leftHand = new LimbGoal();
    public LimbGoal rightHand = new LimbGoal();

    // 提交各部位输入；骨骼实际由模型 RigBuilder 按四层顺序求解。
    internal void Apply(float weight, Vector2 footContacts)
    {
        if (grounding)
            grounding.SetInfluence(weight, footContacts);
        pelvis.Apply(weight);
        torso.Apply(weight);
        leftShoulder.Apply(weight);
        rightShoulder.Apply(weight);
        leftHand.Apply(weight);
        rightHand.Apply(weight);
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

    // 保存单侧手的世界空间目标和可选的肘部弯曲提示。
    [Serializable]
    public sealed class LimbGoal
    {
        [SerializeField] private TwoBoneIKConstraint chain;
        public Transform target; // 手腕的目标世界位姿。
        public Transform hint;
        [Range(0f, 1f)] public float positionWeight = 1f;
        [Range(0f, 1f)] public float rotationWeight = 1f;
        [Range(0f, 1f)] public float hintWeight = 1f;

        // 更新已绑定的目标代理，使运行时可更换目标而无需重建动画图。
        internal void Apply(float influence)
        {
            if (!chain)
                return;

            float weight = target ? influence : 0f;
            chain.weight = positionWeight > 0f || rotationWeight > 0f ? weight : 0f;
            if (weight <= 0f)
                return;

            ref var data = ref chain.data;
            data.target.SetPositionAndRotation(target.position, target.rotation);
            data.targetPositionWeight = positionWeight;
            data.targetRotationWeight = rotationWeight;
            data.hintWeight = hint ? hintWeight * positionWeight : 0f;
            if (hint)
                data.hint.position = hint.position;
        }
    }
}
