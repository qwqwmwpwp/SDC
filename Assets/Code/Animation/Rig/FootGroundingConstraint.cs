using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations.Rigging;

// 在骨盆补偿之前捕获基础脚姿，后续的双骨骼约束同时处理踝部位置和脚掌朝向。
public sealed class FootGroundingConstraint : RigConstraint<FootGroundingJob, FootGroundingData, FootGroundingBinder>
{
    // 提交本帧采样精度，仅在采样启停时使历史补偿失效。
    internal void SetInfluence(float influence, bool singlePoint)
    {
        bool active = isActiveAndEnabled && influence > 0f;
        if (active != data.sampling)
            data.generation++;
        data.sampling = active;
        data.singlePoint = singlePoint;
        weight = active ? influence : 0f;
    }

    // 断开或停用采样时释放两条腿，避免目标代理停在上一次命中点。
    private void OnDisable()
    {
        SetInfluence(0f, false);
        data.left.EnableTarget(false);
        data.right.EnableTarget(false);
    }
}

// 单侧脚链及其相对于踝骨的鞋底标定点。
[Serializable]
public struct GroundFootBinding
{
    public TwoBoneIKConstraint leg;
    public SolePoints sole;

    public bool IsValid() => leg && leg.IsValid() && sole.IsValid();

    // 胶囊着地或骨盆仍在回正时开放目标，最终的接触与旋转权重由动画流写入。
    internal void EnableTarget(bool available)
    {
        if (leg) leg.weight = available ? 1f : 0f;
    }
}

// 主点、前掌、脚尖与外侧点用于探测，脚跟只参与高度判断，不增加物理查询。
[Serializable]
public struct SolePoints
{
    public Vector3 anchor, heel, forefoot, toe, outside;

    // 检查鞋底纵向和侧向能否确定平面。
    public bool IsValid() => Vector3.Cross(forefoot - anchor, outside - forefoot).sqrMagnitude > 1e-9f;

    // 用同一矩阵转换全部鞋底点。
    public SolePoints TransformBy(Matrix4x4 matrix) => new SolePoints
    {
        anchor = matrix.MultiplyPoint3x4(anchor), heel = matrix.MultiplyPoint3x4(heel),
        forefoot = matrix.MultiplyPoint3x4(forefoot),
        toe = matrix.MultiplyPoint3x4(toe), outside = matrix.MultiplyPoint3x4(outside)
    };
}

// 维护骨架和地面探测配置及探测有效期。
[Serializable]
public struct FootGroundingData : IAnimationJobData
{
    [NonSerialized] internal CapsuleCollider capsule; // 挂载外观时由当前角色提供。
    public Transform pelvis;
    public GroundFootBinding left, right;
    public FootGroundProbe probe;
    [NonSerialized] public bool sampling;
    [NonSerialized] public bool singlePoint; // 本帧每脚只查询鞋底主点。
    [NonSerialized] public int generation;

    // 确认两条腿与主点配置均可求解。
    public bool ValidBones => pelvis && probe != null && left.IsValid() && right.IsValid();
    public bool IsValid() => capsule && ValidBones;

    // 为新增约束建立默认探测配置。
    public void SetDefaultValues()
    {
        this = default;
        probe = new FootGroundProbe();
    }
}

// 在图构建和销毁时管理原生帧缓存，物理查询留在主线程。
public sealed class FootGroundingBinder : AnimationJobBinder<FootGroundingJob, FootGroundingData>
{
    // 绑定模型骨骼和同一动画流内的下游约束。
    public override FootGroundingJob Create(Animator animator, ref FootGroundingData data, Component component)
    {
        if (!animator.TryGetComponent<FootSupportChannels>(out var channels))
            throw new InvalidOperationException("模型 Animator 缺少双脚支撑通道。");
        // 新图的零初始化缓存必须先发布一次目标清理，即使角色已经卧倒。
        data.generation++;
        data.probe.Bind();
        return new FootGroundingJob
        {
            leftSupport = FloatProperty.Bind(animator, channels, nameof(FootSupportChannels.leftSupport)),
            rightSupport = FloatProperty.Bind(animator, channels, nameof(FootSupportChannels.rightSupport)),
            pelvis = ReadWriteTransformHandle.Bind(animator, data.pelvis),
            left = GroundLegJob.Bind(animator, data.left),
            right = GroundLegJob.Bind(animator, data.right),
            frames = new NativeArray<GroundFootFrame>(2, Allocator.Persistent),
            pelvisState = new NativeArray<GroundPelvisState>(1, Allocator.Persistent)
        };
    }

    // 在动画求值前同步骨盆状态、地面样本和两侧脚部约束。
    public override void Update(FootGroundingJob job, ref FootGroundingData data)
    {
        if (!Application.isPlaying)
            return;
        // 停止采样的第一帧仍清理上次的目标，后续静止帧跳过地面准备。
        if (!data.sampling && job.frames[0].generation == data.generation &&
            job.frames[1].generation == data.generation) return;
        var pelvis = job.pelvisState[0];
        data.probe.Prepare(job.frames, ref pelvis, ref data);
        job.pelvisState[0] = pelvis;
        bool active = pelvis.appliedDrop > 0f || job.frames[0].Grounded;
        data.left.EnableTarget(active);
        data.right.EnableTarget(active);
    }

    // 随动画图释放该角色的脚部样本和骨盆状态。
    public override void Destroy(FootGroundingJob job)
    {
        job.frames.Dispose();
        job.pelvisState.Dispose();
    }
}
