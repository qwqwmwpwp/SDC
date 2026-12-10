using RPG4.Backpack.Items;
using RPG4.Combat;
using UnityEngine;

// 保存扣弹前最终求值后的武器世界姿势和本发使用的表现资源。
internal readonly struct WeaponShotOrigin
{
    // 固定枪口、躯干处的阻挡检测起点和武器视听资源。
    internal WeaponShotOrigin(ItemId weaponId, Pose muzzle, Vector3 shoulder, WeaponShotEffects effects)
    {
        WeaponId = weaponId;
        Muzzle = muzzle;
        Shoulder = shoulder;
        Effects = effects;
    }

    internal ItemId WeaponId { get; }
    internal Pose Muzzle { get; }
    internal Vector3 Shoulder { get; }
    internal WeaponShotEffects Effects { get; }
}
