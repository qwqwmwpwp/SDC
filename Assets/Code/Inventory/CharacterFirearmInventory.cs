using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;

// 将手持枪械的换匣、上膛和扣弹限定在其所属角色的库存事务中。
internal sealed class CharacterFirearmInventory : IFirearmInventory
{
    private readonly RoleLoadoutController role;
    private readonly List<(RuntimeItem item, int count, int order)> candidates = new();
    public ItemManifestCatalog Catalog => role.ManifestCatalog;

    // 绑定本角色实际持有物品的库存端。
    internal CharacterFirearmInventory(RoleLoadoutController role) => this.role = role;

    // 从本角色的当前装备读取开火条件。
    public bool CanFire(ItemId weaponId) => role && role.isActiveAndEnabled && role.CanFire(weaponId);

    // 申请阶段找到首个非空兼容弹匣即返回，放置预检交给开始换弹的时点。
    public bool HasCompatibleMagazine(RuntimeItem weapon)
    {
        if (!IsEquipped(weapon.ItemId)) return false;
        foreach (RuntimeItem item in role.EnumerateOwnedRootItems())
        {
            if (IsLoadedCompatibleMagazine(weapon, item)) return true;
        }
        return false;
    }

    // 统计角色持有的独立有弹兼容匣，与换弹申请共用适配规则。
    internal int CountSpareMagazines(RuntimeItem weapon)
    {
        int count = 0;
        foreach (RuntimeItem item in role.EnumerateOwnedRootItems())
            if (IsLoadedCompatibleMagazine(weapon, item)) count++;
        return count;
    }

    // 排除空匣与不兼容物品，枚举方负责限定所属角色和独立物品。
    private bool IsLoadedCompatibleMagazine(RuntimeItem weapon, RuntimeItem item) =>
        item.MagazineState?.RoundCount > 0 && AcceptsMagazine(weapon, item);

    // 开始换弹时按弹量优先、同量沿库存顺序逐个预检交换。
    public bool TrySelectReloadMagazine(RuntimeItem weapon, out ItemId magazineId)
    {
        magazineId = ItemId.None;
        if (!IsEquipped(weapon.ItemId)) return false;
        candidates.Clear();
        foreach (RuntimeItem item in role.EnumerateOwnedRootItems())
        {
            int count = item.MagazineState?.RoundCount ?? 0;
            if (count > 0) candidates.Add((item, count, candidates.Count));
        }
        candidates.Sort((left, right) => left.count != right.count
            ? right.count.CompareTo(left.count) : left.order.CompareTo(right.order));
        foreach (var candidate in candidates)
        {
            if (!AcceptsMagazine(weapon, candidate.item) ||
                !role.CanExchangeWeaponMagazine(weapon.ItemId, candidate.item.ItemId, out _)) continue;
            magazineId = candidate.item.ItemId;
            return true;
        }
        return false;
    }

    // 申请与正式选匣共用当前枪械的兼容规则。
    private bool AcceptsMagazine(RuntimeItem weapon, RuntimeItem item) =>
        weapon.Assembly.CanAccept(ItemAssemblySlots.Magazine, item, Catalog);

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
