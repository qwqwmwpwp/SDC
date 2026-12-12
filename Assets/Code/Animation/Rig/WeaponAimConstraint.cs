using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Animations.Rigging;

// 在双臂 IK 之前，让本帧躯干和武器朝向输入管线提供的世界目标。
public sealed class WeaponAimConstraint : RigConstraint<WeaponAimJob, WeaponAimData, WeaponAimBinder> { }

// 绑定躯干、零姿势修正挂点和常驻瞄准轴，配置躯干承担的转动比例。
[Serializable]
public struct WeaponAimData : IAnimationJobData
{
    public Transform chest, mount;
    [SyncSceneToStream] public Transform axis;
    [SyncSceneToStream, HideInInspector] public Vector3 worldTarget;
    [SyncSceneToStream, HideInInspector] public float shoulderWeight, targetWeight, recoil;
    [SyncSceneToStream, Range(0f, 1f)] public float pitchShare, yawShare;
    [SyncSceneToStream, Range(0f, 90f)] public float maxChestYaw;

    // 武器随胸口移动，瞄准轴与双手目标共用挂点的局部空间。
    public bool IsValid() => chest && mount && axis && mount.IsChildOf(chest) && axis.parent == mount;

    // 以胸口承担主要俯仰、少量水平转动作为初始姿态。
    public void SetDefaultValues()
    {
        this = default;
        pitchShare = 0.8f;
        yawShare = 0.45f;
        maxChestYaw = 35f;
    }
}

// 在同一个动画流中先转胸口，再绕武器标定点消除剩余角差。
public struct WeaponAimJob : IWeightedAnimationJob
{
    public ReadWriteTransformHandle chest, mount;
    public ReadOnlyTransformHandle axis;
    public Vector3Property target;
    public FloatProperty pitchShare, yawShare, maxChestYaw, shoulderWeight, targetWeight, recoil;
    public FloatProperty jobWeight { get; set; }

    // 角色根运动继续由刚体控制。
    public void ProcessRootMotion(AnimationStream stream) { }

    // 从标定挂点的中立姿势求解，保证权重归零和重复求值都不会残留偏移。
    public void ProcessAnimation(AnimationStream stream)
    {
        mount.SetLocalPosition(stream, Vector3.zero);
        mount.SetLocalRotation(stream, Quaternion.identity);
        float weight = jobWeight.Get(stream);
        if (weight <= 0f)
        {
            AnimationRuntimeUtils.PassThrough(stream, chest);
            return;
        }

        float aimWeight = weight * targetWeight.Get(stream);
        if (aimWeight > 0f) AimAtTarget(stream, aimWeight);
        else AnimationRuntimeUtils.PassThrough(stream, chest);
        ApplyStockPose(stream, weight);
    }

    // 先绕枪托标定点完成瞄准，抬枪和后坐共用随后求值的武器轴。
    private void AimAtTarget(AnimationStream stream, float weight)
    {
        Vector3 point = target.Get(stream);
        axis.GetGlobalTR(stream, out Vector3 pivot, out Quaternion orientation);
        Vector3 desired = point - pivot;
        if (desired.sqrMagnitude < 1e-8f)
            return;
        Vector3 forward = orientation * Vector3.forward;
        Quaternion torsoTurn = ChestTurn(stream, forward, desired.normalized, weight);
        chest.SetRotation(stream, torsoTurn * chest.GetRotation(stream));

        // 胸口已经带动武器，重新读取轴线，再围绕靠近枪托的标定点转动。
        axis.GetGlobalTR(stream, out pivot, out orientation);
        desired = point - pivot;
        if (desired.sqrMagnitude < 1e-8f)
            return;
        Quaternion residual = Quaternion.FromToRotation(orientation * Vector3.forward, desired);
        Quaternion correction = Quaternion.Slerp(Quaternion.identity, residual, weight);
        mount.GetGlobalTR(stream, out Vector3 position, out Quaternion rotation);
        mount.SetGlobalTR(stream, pivot + correction * (position - pivot), correction * rotation);
    }

    // 低持时枪托向下向前，抵肩后沿枪轴后移并绕枪托轻抬枪口，双腕随后解算。
    private void ApplyStockPose(AnimationStream stream, float weight)
    {
        float lowered = (1f - shoulderWeight.Get(stream)) * weight;
        float kick = recoil.Get(stream) * weight;
        axis.GetGlobalTR(stream, out Vector3 pivot, out Quaternion basis);
        Vector3 forward = basis * Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        if (right.sqrMagnitude < 0.0001f) right = basis * Vector3.right;
        Quaternion pitch = Quaternion.AngleAxis(18f * lowered - 3f * kick, right.normalized);
        Vector3 offset = Vector3.down * (0.085f * lowered) + forward * (0.035f * lowered - 0.035f * kick);
        mount.GetGlobalTR(stream, out Vector3 position, out Quaternion rotation);
        mount.SetGlobalTR(stream, pivot + pitch * (position - pivot) + offset, pitch * rotation);
    }

    // 绕世界竖轴分担水平角，再绕修正后的横轴分担仰俯角，保留动画原有的侧倾。
    private Quaternion ChestTurn(AnimationStream stream, Vector3 forward, Vector3 desired, float weight)
    {
        Vector3 flat = Vector3.ProjectOnPlane(forward, Vector3.up);
        Vector3 heading = Vector3.ProjectOnPlane(desired, Vector3.up);
        float yaw = Vector3.SignedAngle(flat, heading, Vector3.up) * yawShare.Get(stream);
        float limit = maxChestYaw.Get(stream);
        var horizontal = Quaternion.AngleAxis(Mathf.Clamp(yaw, -limit, limit) * weight, Vector3.up);
        Vector3 right = Vector3.Cross(Vector3.up, horizontal * flat);
        float pitch = Mathf.Asin(Mathf.Clamp(desired.y, -1f, 1f)) - Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f));
        return Quaternion.AngleAxis(-pitch * Mathf.Rad2Deg * pitchShare.Get(stream) * weight, right) * horizontal;
    }
}

// 创建姿态句柄并将世界瞄准点绑定到逐帧同步的属性。
public sealed class WeaponAimBinder : AnimationJobBinder<WeaponAimJob, WeaponAimData>
{
    // 只绑定角色的常驻节点，换装时由挂点同步新武器的轴线。
    public override WeaponAimJob Create(Animator animator, ref WeaponAimData data, Component component)
    {
        return new WeaponAimJob
        {
            chest = ReadWriteTransformHandle.Bind(animator, data.chest),
            mount = ReadWriteTransformHandle.Bind(animator, data.mount),
            axis = ReadOnlyTransformHandle.Bind(animator, data.axis),
            target = Vector3Property.Bind(animator, component,
                ConstraintsUtils.ConstructConstraintDataPropertyName(nameof(data.worldTarget))),
            shoulderWeight = BindFloat(animator, component, nameof(data.shoulderWeight)),
            targetWeight = BindFloat(animator, component, nameof(data.targetWeight)),
            recoil = BindFloat(animator, component, nameof(data.recoil)),
            pitchShare = BindFloat(animator, component, nameof(data.pitchShare)),
            yawShare = BindFloat(animator, component, nameof(data.yawShare)),
            maxChestYaw = BindFloat(animator, component, nameof(data.maxChestYaw))
        };
    }

    // 将 Inspector 中可调的姿态参数接入本帧约束属性。
    private static FloatProperty BindFloat(Animator animator, Component component, string field) =>
        FloatProperty.Bind(animator, component, ConstraintsUtils.ConstructConstraintDataPropertyName(field));

    // 作业只持有动画流句柄，无独立分配的缓存。
    public override void Destroy(WeaponAimJob job) { }
}
