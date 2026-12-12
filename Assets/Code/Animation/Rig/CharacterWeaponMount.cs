using UnityEngine;
using UnityEngine.Animations.Rigging;

// 在独立于手臂的挂点上装备武器，并把武器握姿提交给常驻的双手 IK 目标。
[DisallowMultipleComponent]
[RequireComponent(typeof(RigTransform))]
[DefaultExecutionOrder(100)] // 在角色及常规武器 Update 之后、Animator 求值之前提交握点。
public sealed class CharacterWeaponMount : MonoBehaviour
{
    [SerializeField] private TwoBoneIKConstraint leftArm;
    [SerializeField] private TwoBoneIKConstraint rightArm;
    [SerializeField] private WeaponAimConstraint aim;

    private WeaponGrips equipped;
    private float poseInfluence;
    private float aimInfluence;
    private float kick;
    private double kickTime;
    private float leftGrip = 1f, rightGrip = 1f;
    public WeaponGrips Equipped => equipped;
    internal Transform Chest => aim ? aim.data.chest : null;
    internal bool SupportsAim => isActiveAndEnabled && aim && aim.isActiveAndEnabled && equipped && equipped.AimAxis;
    internal bool NeedsAimPoint => isActiveAndEnabled && aim && SupportsAim && aimInfluence > 0f;

    // 两侧腕部约束均需配置可独立写入的目标。
    internal bool HasHandTargets => HasTarget(leftArm) && HasTarget(rightArm) && leftArm.data.target != rightArm.data.target;

    // 校验该件武器能否交给本角色的双腕约束。
    private bool CanEquip(WeaponGrips prefab) => prefab && prefab.HasBothGrips() && HasHandTargets;

    // 在扣弹前固定当前模型最终求值后的枪口和躯干位置，以便事务换装时仍能完成本发。
    internal bool TryCaptureShot(out WeaponShotOrigin origin)
    {
        origin = default;
        if (!isActiveAndEnabled || !equipped || !equipped.ShotView || !equipped.AimAxis)
            return false;

        var view = equipped.ShotView;
        Transform muzzle = view.Muzzle;
        if (!view.isActiveAndEnabled || !view.BoundItemId.IsValid || !muzzle)
            return false;

        Transform chest = Chest;
        Vector3 shoulder = chest ? chest.position : equipped.AimAxis.position;
        origin = new WeaponShotOrigin(view.BoundItemId, new Pose(muzzle.position, muzzle.rotation), shoulder,
            view.CaptureShotEffects());
        return true;
    }

    // 校验两侧绑定后才替换当前实例，失败时保留原武器和握姿。
    public bool TryEquip(WeaponGrips prefab)
    {
        if (!CanEquip(prefab))
            return false;

        WeaponGrips next = Instantiate(prefab, transform, false);
        next.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        Attach(next);
        return true;
    }

    // 切换双手目标、瞄准轴及挂点拥有的模型。
    private void Attach(WeaponGrips next)
    {
        next.BindLeftFingers(leftArm.data.tip);
        Unequip();
        equipped = next;
        SyncWeaponMarkers();
        SetPoseInfluence(poseInfluence, aimInfluence, leftGrip, rightGrip);
    }

    // 先释放双手，再隐藏并销毁旧武器，防止本帧残留握姿或模型。
    public void Unequip()
    {
        ClearKick();
        WeaponGrips previous = equipped;
        equipped = null;
        SetPoseInfluence(poseInfluence, aimInfluence, leftGrip, rightGrip);
        if (previous)
        {
            previous.gameObject.SetActive(false);
            Destroy(previous.gameObject);
        }
    }

    // 全身接管或无装备时释放双手，持枪时按动画层给出的整体权重恢复。
    internal void SetPoseInfluence(float weight, float aimWeight, float leftWeight = 1f, float rightWeight = 1f)
    {
        poseInfluence = weight;
        aimInfluence = aimWeight;
        leftGrip = leftWeight;
        rightGrip = rightWeight;
        if (aim)
        {
            aim.weight = equipped && SupportsAim && isActiveAndEnabled ? weight : 0f;
            aim.data.shoulderWeight = aimWeight;
            aim.data.targetWeight = 0f;
        }
        float gripWeight = equipped && isActiveAndEnabled ? weight : 0f;
        if (leftArm)
            leftArm.weight = gripWeight * leftGrip;
        if (rightArm)
            rightArm.weight = gripWeight * rightGrip;
    }

    // 只有装备提供瞄准轴且输入管线提供有效世界目标时才施加瞄准修正。
    internal void SetAimPoint(Vector3? point)
    {
        if (!aim)
            return;
        aim.data.targetWeight = NeedsAimPoint && point.HasValue ? aimInfluence : 0f;
        if (point.HasValue)
            aim.data.worldTarget = point.Value;
    }

    // 两个约束目标必须常驻于此挂点下，以同一局部空间跟随本帧的上身姿态。
    private bool HasTarget(TwoBoneIKConstraint arm) =>
        arm && arm.data.tip && arm.data.target && arm.data.target.parent == transform;

    // 采集本帧武器在挂点内的位移和旋转，随后胸部动画同时带动武器和双手目标。
    private void Update()
    {
        if (!equipped || poseInfluence <= 0f) return;
        SyncWeaponMarkers();
        if (aim) aim.data.recoil = RemainingKick();
    }

    // 每发只在实际提交成功后叠加一次，限制连发最大偏移。
    internal void Kick()
    {
        kick = Mathf.Min(1.5f, RemainingKick() + 1f);
        kickTime = Time.timeAsDouble;
    }

    // 按秒衰减，使不同帧率的回位速度一致。
    private float RemainingKick() => kick * Mathf.Exp(-16f * (float)(Time.timeAsDouble - kickTime));

    // 释放旧枪或角色姿态时立即清除残余后坐。
    internal void ClearKick()
    {
        kick = 0f;
        if (aim) aim.data.recoil = 0f;
    }

    // 待 Animator 和双臂 IK 完成后恢复持握手形，防止步态动画把指节带过护木。
    private void LateUpdate()
    {
        if (equipped && poseInfluence > 0f)
            equipped.ApplyLeftFingerPose(leftArm.weight);
    }

    // 将握点和瞄准轴一起转入挂点空间，切换装备时动画图继续使用同一组目标。
    private void SyncWeaponMarkers()
    {
        SyncMarker(leftArm.data.target, equipped.LeftGrip);
        SyncMarker(rightArm.data.target, equipped.RightGrip);
        if (aim && aim.data.axis && equipped.AimAxis)
            SyncMarker(aim.data.axis, equipped.AimAxis);
    }

    // 将武器标记转换到共同的挂点空间，消除上一帧胸部世界位姿的影响。
    private void SyncMarker(Transform target, Transform marker)
    {
        target.SetLocalPositionAndRotation(transform.InverseTransformPoint(marker.position),
            Quaternion.Inverse(transform.rotation) * marker.rotation);
    }

    // 挂点停用时立即释放手臂约束。
    private void OnDisable() => SetPoseInfluence(poseInfluence, aimInfluence, leftGrip, rightGrip);
}
