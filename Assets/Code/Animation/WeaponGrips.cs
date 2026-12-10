using RPG4.Combat;
using UnityEngine;

// 保存武器预制体上的双腕握点、瞄准轴、枪口视图和可选的左手指握姿。
[DisallowMultipleComponent]
public sealed class WeaponGrips : MonoBehaviour
{
    [SerializeField] private Transform leftGrip;
    [SerializeField] private Transform rightGrip;
    [SerializeField] private Transform aimAxis; // 局部 +Z 指向模型前端，原点位于靠近枪托的轴线上。
    [SerializeField] private WeaponView shotView;
    [SerializeField] private FingerRotation[] leftFingerPose = System.Array.Empty<FingerRotation>();
    private Transform[] leftFingerBones;

    internal Transform LeftGrip => leftGrip;
    internal Transform RightGrip => rightGrip;
    internal Transform AimAxis => aimAxis;
    internal WeaponView ShotView => shotView;

    // 将导入武器的握点、后部瞄准轴和动态枪口视图接入角色挂点。
    internal void BindEquipmentMarkers(Transform left, Transform right, Transform axis, WeaponView view)
    {
        leftGrip = left;
        rightGrip = right;
        aimAxis = axis;
        shotView = view;
    }

    // 两个握点必须是本武器内独立的手腕标定节点。
    internal bool HasBothGrips() =>
        leftGrip && rightGrip && leftGrip != rightGrip &&
        leftGrip != transform && rightGrip != transform &&
        leftGrip.IsChildOf(transform) && rightGrip.IsChildOf(transform);

    // 装备时在当前角色的左腕下解析骨骼路径，换装后由新武器持有自己的绑定。
    internal void BindLeftFingers(Transform wrist)
    {
        leftFingerBones = new Transform[leftFingerPose.Length];
        for (int i = 0; i < leftFingerPose.Length; i++)
        {
            string path = leftFingerPose[i].path;
            if (!string.IsNullOrEmpty(path))
                leftFingerBones[i] = wrist.Find(path);
        }
    }

    // 在腕部 IK 求解后按握持权重叠加指节的标定旋转。
    internal void ApplyLeftFingerPose(float weight)
    {
        if (weight <= 0f || leftFingerBones == null)
            return;

        for (int i = 0; i < leftFingerBones.Length; i++)
        {
            Transform bone = leftFingerBones[i];
            if (bone)
                bone.localRotation = Quaternion.Slerp(bone.localRotation, leftFingerPose[i].rotation, weight);
        }
    }

    // 用相对腕骨的路径和指节的局部旋转描述握住该武器时的手形。
    [System.Serializable]
    private struct FingerRotation
    {
        public string path;
        public Quaternion rotation;
    }
}
