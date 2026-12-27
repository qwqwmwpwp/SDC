using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;

// 只供一次输入决策或界面刷新读取。动作执行时仍需复核武器身份与许可。
internal readonly struct CharacterCombatStatus
{
    private readonly CharacterEquipment equipment;
    private readonly FirearmRuntime gun;
    internal readonly bool AllowsWeapon, IsAttacking, Reloading;
    internal readonly float ReloadPhase;

    internal CharacterCombatStatus(CharacterEquipment equipment, AttackBehavior attack, bool allowsWeapon)
    {
        this.equipment = equipment;
        gun = equipment ? equipment.CurrentWeapon : null;
        AllowsWeapon = allowsWeapon;
        IsAttacking = attack.IsAttacking;
        Reloading = attack.Reloading;
        ReloadPhase = attack.ReloadPhase;
    }

    internal ItemId WeaponId => gun?.ItemId ?? ItemId.None;
    internal ulong ShotSequence => gun?.Item.WeaponState.ShotSequence ?? 0;
    internal double NextShotTime => gun?.NextShotTime ?? 0;
    internal bool Automatic => gun?.Item.WeaponState.Definition.FireMode == WeaponFireMode.Automatic;
    internal bool ChamberEmpty => gun == null || gun.Item.WeaponState.ChamberAmmo.IsEmpty;

    // 弹药参数检查由决策方在库存变化后按需发起，不随每帧读取重复计算。
    internal bool CanFire() => gun != null && equipment.FirearmInventory.CanFire(gun.ItemId);

    // 预测被撤回时可能没有库存提交，HUD 每帧重读余弹及待确认槽位。
    internal bool TryReadAmmo(out (int rounds, bool chambered) ammo, out LoadoutSlotId? pending)
    {
        ammo = default;
        pending = null;
        if (gun == null || equipment.Role == null || !equipment.Role.IsActive) return false;
        ammo = equipment.FirearmInventory.RemainingAmmo(gun.Item);
        pending = equipment.Role.PendingSelection;
        return true;
    }

    // 只有手持身份与已确认库存一致时才显示装备，空槽回退取实际手持槽。
    internal InventoryEntry ReadEquipped(out LoadoutSlotId slot)
    {
        slot = default;
        if (gun == null || equipment.Role == null) return null;
        var item = equipment.Role.CurrentWeaponEntry(out slot);
        return item?.RuntimeItem?.ItemId == WeaponId ? item : null;
    }

    internal int CountSpareMagazines() => gun != null ? equipment.FirearmInventory.CountSpareMagazines(gun.Item) : 0;
}
