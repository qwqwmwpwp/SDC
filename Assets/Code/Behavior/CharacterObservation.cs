using UnityEngine;

// 保存角色最近一次发布的位置与观察点，供其他角色独立读取。
internal readonly struct CharacterObservation
{
    internal readonly Vector3 Feet;
    internal readonly Vector3 Target;

    // 将脚底位置与对应的观察点保存为同一份快照。
    private CharacterObservation(Vector3 feet, Vector3 target)
    {
        Feet = feet;
        Target = target;
    }

    // 尸体可能离开原角色位置，按需读取骨盆而不移动父节点。
    internal static CharacterObservation AtPelvis(Vector3 position) => new CharacterObservation(position, position);

    // 冻结站姿或已获准的倒地观察点，胸部缺失时按倒地进度平滑降低。
    internal static CharacterObservation Capture(Transform root, CharacterWeaponMount mount, float? fallFraction)
    {
        Vector3 feet = root.position;
        Vector3 point = feet + Vector3.up * 1.15f;
        if (fallFraction.HasValue)
        {
            Transform chest = mount ? mount.Chest : null;
            point = chest ? chest.position : Vector3.Lerp(point, feet + root.up * 0.3f, fallFraction.Value);
        }
        return new CharacterObservation(feet, point);
    }
}
