using RPG4.Backpack.Items;
using RPG4.Combat;
using UnityEngine;
using UnityEngine.Animations;

// 将导入装备预制体的标记与模型原点换算到 SDC 的挂点空间。
internal static class SourceWeaponMount
{
    // 保留原版装备视图和配件树，以当前角色的握距换算两个项目的模型单位。
    internal static bool TryEquip(CharacterWeaponMount mount, WeaponGrips reference, RuntimeItem item, out WeaponView view)
    {
        view = null;
        GameObject prefab = item.GetFragment<EquipmentFragment>()?.EquipPrefab;
        if (!prefab || !mount.CanEquip(reference) || !reference.AimAxis) return false;
        var root = new GameObject(prefab.name);
        root.transform.SetParent(mount.transform, false);
        var model = Object.Instantiate(prefab, root.transform, false);
        model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        model.SetActive(true);
        foreach (var constraint in model.GetComponentsInChildren<ParentConstraint>(true)) constraint.enabled = false;
        WeaponView source = model.GetComponentInChildren<WeaponView>(true);
        if (!source || !source.BaseMuzzle || !source.SupportHandGrip) { Object.Destroy(root); return false; }
        Vector3 right = reference.transform.InverseTransformPoint(reference.RightGrip.position);
        Vector3 left = reference.transform.InverseTransformPoint(reference.LeftGrip.position);
        float span = root.transform.InverseTransformPoint(source.SupportHandGrip.position).magnitude;
        if (span <= 0f) { Object.Destroy(root); return false; }
        Quaternion basis = Quaternion.Inverse(reference.transform.rotation);
        Quaternion muzzle = Quaternion.Inverse(root.transform.rotation) * source.BaseMuzzle.rotation;
        model.transform.localRotation = basis * reference.AimAxis.rotation * Quaternion.Inverse(muzzle);
        model.transform.localScale *= (left - right).magnitude / span;
        model.transform.localPosition = right;
        Transform wrist = new GameObject("RightGrip").transform;
        wrist.SetParent(root.transform, false);
        wrist.SetLocalPositionAndRotation(right, basis * reference.RightGrip.rotation);
        Transform axis = new GameObject("AimAxis").transform;
        axis.SetParent(root.transform, false);
        Transform baseMuzzle = source.BaseMuzzle;
        // 取右手在枪管轴上的投影，让瞄准围绕后部旋转，并保留真实枪口的长度。
        Vector3 pivot = baseMuzzle.position - Vector3.Project(baseMuzzle.position - wrist.position, baseMuzzle.forward);
        axis.SetPositionAndRotation(pivot, baseMuzzle.rotation);
        WeaponGrips grips = root.AddComponent<WeaponGrips>();
        grips.BindEquipmentMarkers(source.SupportHandGrip, wrist, axis, source);
        if (!mount.TryAttach(grips)) { Object.Destroy(root); return false; }
        source.Bind(item);
        view = source;
        return true;
    }
}
