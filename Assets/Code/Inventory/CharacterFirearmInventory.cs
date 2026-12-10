using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;

// 将手持枪械的换匣、上膛和扣弹限定在其所属角色的库存事务中。
internal sealed class CharacterFirearmInventory : IFirearmInventory
{
    private readonly RoleLoadoutController role;
    private readonly List<RuntimeItem> candidates = new List<RuntimeItem>();
    public ItemManifestCatalog Catalog => role.ManifestCatalog;

    // 绑定本角色实际持有物品的库存端。
    internal CharacterFirearmInventory(RoleLoadoutController role) => this.role = role;

    // 从本角色的当前装备读取开火条件。
    public bool CanFire(ItemId weaponId) => role && role.isActiveAndEnabled && role.CanFire(weaponId);

    // 按装弹量选择角色持有的兼容弹匣，只在开始换弹时才运行交换预检。
    public bool TrySelectMagazine(RuntimeItem weapon, bool checkPlacement, out ItemId magazineId)
    {
        magazineId = ItemId.None;
        if (!IsEquipped(weapon.ItemId)) return false;
        role.CopyOwnedRootItems(candidates);
        int bestCount = 0;
        foreach (RuntimeItem candidate in candidates)
        {
            int count = candidate.MagazineState?.RoundCount ?? 0;
            if (count <= bestCount || !weapon.Assembly.CanAccept(ItemAssemblySlots.Magazine, candidate, Catalog)) continue;
            if (checkPlacement && !role.CanExchangeWeaponMagazine(weapon.ItemId, candidate.ItemId, out _)) continue;
            bestCount = count;
            magazineId = candidate.ItemId;
        }
        return magazineId.IsValid;
    }

    // 核实物品仍是角色手里的同一支枪。
    private bool IsEquipped(ItemId id) => role && role.isActiveAndEnabled
        && role.CurrentWeaponEntry()?.RuntimeItem?.ItemId == id;

    // 在库存端交换已选弹匣，失败时保留现有弹匣及储物位置。
    public bool TryExchangeMagazine(ItemId weaponId, ItemId magazineId, out string error)
    {
        error = "武器已卸下。";
        return IsEquipped(weaponId) && role.TryExchangeWeaponMagazine(weaponId, magazineId, out error);
    }

    // 通过当前装备的库存事务把一发从弹匣移入空膛。
    public bool TryChamberRound(ItemId weaponId, out string error)
    {
        error = "武器已卸下。";
        return IsEquipped(weaponId) && role.TryChamberRound(weaponId, out error);
    }

    // 库存事务复核当前持有身份并提交实际消耗的一发。
    public bool TryConsumeShot(ItemId weaponId, out ConsumedRound round, out string error)
    {
        round = default;
        error = "角色装备未启用。";
        return role && role.isActiveAndEnabled && role.TryConsumeShot(weaponId, out round, out error);
    }
}
