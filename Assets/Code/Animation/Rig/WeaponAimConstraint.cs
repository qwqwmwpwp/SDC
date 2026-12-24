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
    [SyncSceneToStream, HideInInspector] public Vector3 worldTarget, worldSight;
    [SyncSceneToStream, HideInInspector] public float barrelLength;
    [SyncSceneToStream, HideInInspector] public float shoulderWeight, targetWeight, recoil;
    [SyncSceneToStream, Range(0f, 1f)] public float pitchShare, yawShare;
    [SyncSceneToStream, Range(0f, 90f)] public float maxChestYaw;
    [SyncSceneToStream, Min(0f)] public float chestYawSpeed; // 躯干附加转角的速度上限，度/秒。零表示不限速。
    [SyncSceneToStream, Range(0f, 45f)] public float lowPitch; // 低持时枪口额外下压的角度。
    [SyncSceneToStream, Range(0f, 0.2f)] public float lowDrop; // 枪托下移量，单位米。

    // 武器随胸口移动，瞄准轴与双手目标共用挂点的局部空间。
    public bool IsValid() => chest && mount && axis && mount.IsChildOf(chest) && axis.parent == mount;

    // 胸部承担主要转角，减少横移时前握点相对支撑肩的转动。
    public void SetDefaultValues()
    {
        this = default;
        pitchShare = 0.8f;
        yawShare = 0.8f;
        maxChestYaw = 68f;
        chestYawSpeed = 720f;
        lowPitch = 13f;
        lowDrop = 0.048f;
    }
}

// 在同一个动画流中先转胸口，再绕武器标定点消除剩余角差。
[Unity.Burst.BurstCompile]
public struct WeaponAimJob : IWeightedAnimationJob
{
    public ReadWriteTransformHandle chest, mount;
    public ReadOnlyTransformHandle axis;
    public Vector3Property target, sight;
    public FloatProperty barrelLength;
    public FloatProperty pitchShare, yawShare, maxChestYaw, chestYawSpeed, lowPitch, lowDrop;
    public FloatProperty shoulderWeight, targetWeight, recoil;
    private float chestYaw;
    public FloatProperty jobWeight { get; set; }

    // 角色根运动继续由刚体控制。
    public void ProcessRootMotion(AnimationStream stream) { }

    // 从标定挂点的中立姿势求解，保证权重归零和重复求值都不会残留偏移。
    public void ProcessAnimation(AnimationStream stream)
    {
        mount.SetLocalPosition(stream, Vector3.zero);
        mount.SetLocalRotation(stream, Quaternion.identity);
        float weight = jobWeight.Get(stream);
        float aimWeight = weight * targetWeight.Get(stream);
        if (aimWeight > 0f)
            AimAtTarget(stream, aimWeight);
        else
        {
            chestYaw = 0f;
            AnimationRuntimeUtils.PassThrough(stream, chest);
        }
        if (weight > 0f) ApplyStockPose(stream, weight, aimWeight);
    }

    // 先绕枪托标定点完成瞄准，抬枪和后坐共用随后求值的武器轴。
    private void AimAtTarget(AnimationStream stream, float weight)
    {
        Vector3 point = target.Get(stream);
        Vector3 view = sight.Get(stream);
        Vector3 fromChest = point - chest.GetPosition(stream);
        float length = barrelLength.Get(stream);
        axis.GetGlobalTR(stream, out Vector3 pivot, out Quaternion orientation);
        Vector3 desired = ShotAim.Resolve(view, fromChest, point - pivot, length);
        if (desired.sqrMagnitude < 1e-8f)
            return;
        Vector3 forward = orientation * Vector3.forward;
        Quaternion torsoTurn = ChestTurn(stream, forward, desired, weight);
        chest.SetRotation(stream, torsoTurn * chest.GetRotation(stream));

        // 胸口已经带动武器，重新读取轴线，再围绕靠近枪托的标定点转动。
        axis.GetGlobalTR(stream, out pivot, out orientation);
        Vector3 direction = ShotAim.Resolve(view, fromChest, point - pivot, length);
        if (direction.sqrMagnitude < 1e-8f)
            return;
        // 枪轴当帧吃完胸部未承担的角差。急转穿过正后方时，保持枪身相对于竖直方向的侧倾。
        Vector3 current = orientation * Vector3.forward;
        Quaternion residual = Mathf.Abs(current.y) < 0.9999f && Mathf.Abs(direction.y) < 0.9999f
            ? Quaternion.LookRotation(direction) * Quaternion.Inverse(Quaternion.LookRotation(current))
            : Quaternion.FromToRotation(current, direction);
        Quaternion correction = weight >= 1f ? residual : Quaternion.Slerp(Quaternion.identity, residual, weight);
        mount.GetGlobalTR(stream, out Vector3 position, out Quaternion rotation);
        mount.SetGlobalTR(stream, pivot + correction * (position - pivot), correction * rotation);
    }

    // 低持时绕枪托下压，避免把握点向前推到臂长之外。后坐沿枪轴后移并抬起枪口。
    private void ApplyStockPose(AnimationStream stream, float weight, float aimWeight)
    {
        float lowered = (1f - shoulderWeight.Get(stream)) * weight;
        float kick = recoil.Get(stream) * weight;
        if (lowered == 0f && kick == 0f) return;
        axis.GetGlobalTR(stream, out Vector3 pivot, out Quaternion basis);
        Vector3 forward = basis * Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        if (right.sqrMagnitude < 0.0001f) right = basis * Vector3.right;
        // 抵肩后相机反馈已进入世界目标，保留枪托后移，避免再给瞄准轴叠一次上跳。
        Quaternion pitch = Quaternion.AngleAxis(lowPitch.Get(stream) * lowered - 3f * kick * (1f - aimWeight), right.normalized);
        Vector3 offset = Vector3.down * (lowDrop.Get(stream) * lowered) - forward * (0.035f * kick);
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
        // 正后方的有符号夹角会在 ±180° 之间跳变。只约束躯干，绝不延迟枪口目标。
        float requested = Mathf.Clamp(yaw, -limit, limit) * weight;
        float speed = chestYawSpeed.Get(stream);
        chestYaw = speed > 0f ? Mathf.MoveTowards(chestYaw, requested, speed * Mathf.Abs(stream.deltaTime)) : requested;
        var horizontal = Quaternion.AngleAxis(chestYaw, Vector3.up);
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
            sight = Vector3Property.Bind(animator, component,
                ConstraintsUtils.ConstructConstraintDataPropertyName(nameof(data.worldSight))),
            barrelLength = BindFloat(animator, component, nameof(data.barrelLength)),
            shoulderWeight = BindFloat(animator, component, nameof(data.shoulderWeight)),
            targetWeight = BindFloat(animator, component, nameof(data.targetWeight)),
            recoil = BindFloat(animator, component, nameof(data.recoil)),
            lowPitch = BindFloat(animator, component, nameof(data.lowPitch)),
            lowDrop = BindFloat(animator, component, nameof(data.lowDrop)),
            pitchShare = BindFloat(animator, component, nameof(data.pitchShare)),
            yawShare = BindFloat(animator, component, nameof(data.yawShare)),
            chestYawSpeed = BindFloat(animator, component, nameof(data.chestYawSpeed)),
            maxChestYaw = BindFloat(animator, component, nameof(data.maxChestYaw))
        };
    }

    // 将 Inspector 中可调的姿态参数接入本帧约束属性。
    private static FloatProperty BindFloat(Animator animator, Component component, string field) =>
        FloatProperty.Bind(animator, component, ConstraintsUtils.ConstructConstraintDataPropertyName(field));

    // 作业只持有动画流句柄，无独立分配的缓存。
    public override void Destroy(WeaponAimJob job) { }
}
