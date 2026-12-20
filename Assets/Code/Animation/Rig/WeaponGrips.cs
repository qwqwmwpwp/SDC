using RPG4.Combat;
using UnityEngine;

// 保存武器预制体上的双腕握点、瞄准轴、枪口视图和可选的双手握姿。
[DisallowMultipleComponent]
public sealed class WeaponGrips : MonoBehaviour
{
    [SerializeField] private Transform leftGrip;
    [SerializeField] private Transform rightGrip;
    [SerializeField] private Transform aimAxis; // 局部 +Z 指向模型前端，原点位于靠近枪托的轴线上。
    [SerializeField] private WeaponView shotView;
    [SerializeField] private WeaponHandPose handPose;
    private Pose leftPose, rightPose, axisPose;

    internal WeaponHandPose HandPose => handPose;
    internal Transform AimAxis => aimAxis;
    internal WeaponView ShotView => shotView;

    // 两个握点必须是本武器内独立的手腕标定节点。
    internal bool HasBothGrips() =>
        leftGrip && rightGrip && leftGrip != rightGrip &&
        leftGrip != transform && rightGrip != transform &&
        leftGrip.IsChildOf(transform) && rightGrip.IsChildOf(transform);

    // 握点可能位于带缩放的模型子级。装备时统一转入挂点空间，枪口仍由武器视图实时提供。
    internal void Bind(Transform mount)
    {
        Quaternion inverse = Quaternion.Inverse(mount.rotation);
        Pose LocalPose(Transform marker) =>
            new Pose(mount.InverseTransformPoint(marker.position), inverse * marker.rotation);
        leftPose = LocalPose(leftGrip);
        rightPose = LocalPose(rightGrip);
        if (aimAxis) axisPose = LocalPose(aimAxis);
    }

    // 每次提交都使用缓存的局部标定，Animator 重绑后也能恢复常驻目标。
    internal void ApplyTargets(Transform left, Transform right, Transform axis)
    {
        left.SetLocalPositionAndRotation(leftPose.position, leftPose.rotation);
        right.SetLocalPositionAndRotation(rightPose.position, rightPose.rotation);
        if (axis && aimAxis) axis.SetLocalPositionAndRotation(axisPose.position, axisPose.rotation);
    }
}
