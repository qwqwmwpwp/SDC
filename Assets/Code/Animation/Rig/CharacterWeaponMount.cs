using System;
using RPG4.Backpack.Items;
using UnityEngine;
using UnityEngine.Animations.Rigging;

// 在独立于手臂的挂点上装备武器，并把武器握姿提交给常驻的双手 IK 目标。
[DisallowMultipleComponent]
[RequireComponent(typeof(RigTransform))]
[DefaultExecutionOrder(100)] // 在角色完成帧末提交后应用当前武器的指节握姿。
public sealed class CharacterWeaponMount : MonoBehaviour
{
    [SerializeField] private TwoBoneIKConstraint leftArm;
    [SerializeField] private TwoBoneIKConstraint rightArm;
    [SerializeField] private WeaponAimConstraint aim;

    private WeaponGrips equipped;
    private WeaponHandPose boundPose;
    private WeaponHandPose.Binding leftFingers, rightFingers;
    private bool poseFingers;
    private float poseInfluence, aimInfluence;
    private float leftGrip, rightGrip;
    private float kick;
    private double kickTime, nextFlash;
    public WeaponGrips Equipped => equipped;
    internal Transform Chest => aim ? aim.data.chest : null;
    internal bool SupportsAim => isActiveAndEnabled && aim && aim.isActiveAndEnabled && equipped && equipped.AimAxis;
    internal bool NeedsAimPoint => aimInfluence > 0f && SupportsAim;

    // 两侧腕部约束均需配置可独立写入的目标。
    public bool HasHandTargets => HasTarget(leftArm) && HasTarget(rightArm) && leftArm.data.target != rightArm.data.target;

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

    // 可靠消息重传后多发可能同帧到达。只错开远端枪焰和后坐，不推迟伤害与扣弹。
    internal void PlayRemoteShot(WeaponShotOrigin origin)
    {
        double now = Time.timeAsDouble;
        double start = Math.Max(now, nextFlash);
        nextFlash = Math.Min(start + 0.05, now + 0.15);
        if (start > now) StartCoroutine(DelayedFlash(origin.WeaponId, (float)(start - now)));
        else PlayShot(origin, true);
    }

    // 排队期间已经换枪时放弃这次表现。
    private System.Collections.IEnumerator DelayedFlash(ItemId weapon, float seconds)
    {
        yield return new WaitForSeconds(seconds);
        if (TryCaptureShot(out var origin) && origin.WeaponId == weapon) PlayShot(origin, true);
    }

    // 本机后坐由 CharacterWeaponExecution 连同镜头反馈提交，远端只需驱动挂点。
    internal void PlayShot(WeaponShotOrigin origin, bool kick)
    {
        try { origin.Effects.Play(origin.Muzzle); }
        catch (Exception error) { Debug.LogException(error, this); }
        if (kick && equipped && equipped.ShotView && equipped.ShotView.BoundItemId == origin.WeaponId) Kick();
    }

    // 校验两侧绑定后才替换当前实例，失败时保留原武器和握姿。
    public bool TryEquip(WeaponGrips prefab)
    {
        if (!prefab || !prefab.HasBothGrips() || !HasHandTargets)
            return false;

        WeaponGrips next = Instantiate(prefab, transform, false);
        next.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        next.Bind(transform);
        Unequip();
        equipped = next;
        if (equipped.HandPose && boundPose != equipped.HandPose)
        {
            boundPose = equipped.HandPose;
            leftFingers = new WeaponHandPose.Binding(boundPose, leftArm.data.tip, true);
            rightFingers = new WeaponHandPose.Binding(boundPose, rightArm.data.tip, false);
        }
        ApplyPose();
        return true;
    }

    // 先释放双手，再隐藏并销毁旧武器，防止本帧残留握姿或模型。
    public void Unequip()
    {
        if (nextFlash > Time.timeAsDouble) StopAllCoroutines();
        nextFlash = 0;
        WeaponGrips previous = equipped;
        equipped = null;
        ReleasePose();
        if (previous)
        {
            previous.gameObject.SetActive(false);
            Destroy(previous.gameObject);
        }
    }

    // 角色控制每条手臂的总权重。各臂目标的位置和旋转权重留给动画独立控制。
    internal void SetPoseInfluence(float weight, float aimWeight, float leftWeight, float rightWeight, bool fingers)
    {
        poseInfluence = weight;
        aimInfluence = weight > 0f ? aimWeight : 0f;
        leftGrip = weight * leftWeight;
        rightGrip = weight * rightWeight;
        poseFingers = fingers;
        ApplyPose();
    }

    // 动画求值前统一写入握姿和后坐。视角模块随后才会提供本帧的世界目标。
    private void ApplyPose()
    {
        bool active = poseInfluence > 0f && equipped && isActiveAndEnabled;
        if (leftArm) leftArm.weight = active ? leftGrip : 0f;
        if (rightArm) rightArm.weight = active ? rightGrip : 0f;
        if (aim)
        {
            bool enabledAim = active && SupportsAim;
            aim.weight = enabledAim ? poseInfluence : 0f;
            aim.data.shoulderWeight = enabledAim ? aimInfluence : 0f;
            aim.data.targetWeight = 0f;
            aim.data.recoil = enabledAim ? RemainingKick() : 0f;
        }
        if (active)
            equipped.ApplyTargets(leftArm.data.target, rightArm.data.target, aim ? aim.data.axis : null);
    }

    // 只有装备提供瞄准轴且输入管线提供有效世界目标时才施加瞄准修正。
    internal void SetAimPoint(Vector3? point, Vector3 sight = default)
    {
        if (!aim) return;
        aim.data.targetWeight = NeedsAimPoint && point.HasValue ? aimInfluence : 0f;
        if (aim.data.targetWeight <= 0f) return;
        aim.data.worldTarget = point.Value;
        aim.data.worldSight = sight;
        // 动画求值前只取武器自身的标定长度。枪口配件可替换，不缓存上一把枪的长度或朝向。
        Transform muzzle = sight.sqrMagnitude > 0f && equipped.ShotView ? equipped.ShotView.Muzzle : null;
        aim.data.barrelLength = muzzle ? Vector3.Distance(muzzle.position, equipped.AimAxis.position) : 0f;
    }

    // 两个约束目标必须常驻于此挂点下，以同一局部空间跟随本帧的上身姿态。
    private bool HasTarget(TwoBoneIKConstraint arm) =>
        arm && arm.data.tip && arm.data.target && arm.data.target.parent == transform;

    // 每发只在实际提交成功后叠加一次，限制连发最大偏移。
    internal void Kick()
    {
        kick = Mathf.Min(1.5f, RemainingKick() + 1f);
        kickTime = Time.timeAsDouble;
    }

    // 按秒衰减，使不同帧率的回位速度一致。
    private float RemainingKick()
    {
        if (kick <= 0f) return 0f;
        float value = kick * Mathf.Exp(-16f * (float)(Time.timeAsDouble - kickTime));
        if (value < 0.0001f) kick = value = 0f;
        return value;
    }

    // 释放旧枪或角色姿态时立即清除残余后坐。
    internal void ClearKick()
    {
        kick = 0f;
        if (aim) aim.data.recoil = 0f;
    }

    // 指节跟随各自腕部权重，动画或受击可以单独松手。
    private void LateUpdate()
    {
        if (!poseFingers || poseInfluence <= 0f || !equipped || !equipped.HandPose) return;
        leftFingers.Apply(leftArm.weight * leftArm.data.targetPositionWeight);
        rightFingers.Apply(rightArm.weight * rightArm.data.targetPositionWeight);
    }

    // 卸装或挂点停用后立即释放手臂，旧枪的后坐和世界目标不随角色需求恢复。
    private void ReleasePose()
    {
        kick = 0f;
        ApplyPose();
    }

    private void OnEnable() => ApplyPose();
    private void OnDisable() => ReleasePose();
}
