using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;

// 将手持枪械的换匣、上膛和扣弹限定在其所属角色的库存事务中。
internal sealed class CharacterFirearmInventory : IFirearmInventory
{
    private readonly RoleInventory role;
    private readonly List<(RuntimeItem item, int count, int order)> candidates = new();
    public ItemManifestCatalog Catalog => role.ManifestCatalog;
    public bool IsAuthority => role.IsAuthority;
    private ItemId predictedWeapon;
    private ulong predictedSequence, firstRequest;
    internal ulong RequestId { get; private set; }

    // 绑定本角色实际持有物品的库存端。
    internal CharacterFirearmInventory(RoleInventory role)
    {
        this.role = role;
    }

    // 私有副本的权威弹序随库存事务推进。一次收到多发回执也只需保留最新预测序号。
    private int PendingShots(RuntimeItem weapon)
    {
        if (IsAuthority || weapon?.ItemId != predictedWeapon ||
            predictedSequence <= weapon.WeaponState.ShotSequence) return 0;
        return (int)(predictedSequence - weapon.WeaponState.ShotSequence);
    }

    // HUD 读取预测后的供弹结果。权威库存未改变时，拒绝回执也能立即恢复余弹。
    internal (int rounds, bool chambered) RemainingAmmo(RuntimeItem weapon)
    {
        var state = weapon.WeaponState;
        int rounds = state.Magazine?.MagazineState?.RoundCount ?? 0;
        int pending = PendingShots(weapon);
        return (System.Math.Max(0, rounds - pending), !state.ChamberAmmo.IsEmpty && pending <= rounds);
    }

    public bool CanFire(ItemId weaponId)
    {
        if (role == null || !role.IsActive) return false;
        if (IsAuthority) return role.CanFire(weaponId);
        return TryPredict(weaponId, false, out _);
    }

    // 授权端只有这一处扣弹。预测不能代替主机接受带有单发要求的请求。
    public bool TryStartShot(ItemId weaponId, out ConsumedRound round, ShotRequirements? requirements = null)
    {
        round = default;
        if (role == null || !role.IsActive) return false;
        if (IsAuthority) return role.TryConsumeShot(weaponId, out round, out _, requirements);
        return !requirements.HasValue && TryPredict(weaponId, true, out round);
    }

    private bool TryPredict(ItemId weaponId, bool advance, out ConsumedRound round)
    {
        round = default;
        if (role.SelectionPending) return false;
        RuntimeItem item = role.CurrentWeaponEntry()?.RuntimeItem;
        if (item == null || item.ItemId != weaponId) return false;
        int pending = PendingShots(item);
        if (!FirearmAmmoRules.TryPreviewShot(item, Catalog, pending, out round)) return false;
        if (!advance) return true;
        NextRequest();
        if (pending == 0) firstRequest = RequestId;
        predictedWeapon = weaponId;
        predictedSequence = round.Sequence;
        return true;
    }

    // 某发被拒后，其后的预测均依赖错误的弹序。旧批次的迟到拒绝不能清除新一轮预测。
    internal void RejectShot(ItemId weapon, ulong request)
    {
        if (weapon != predictedWeapon || request < firstRequest || request > RequestId) return;
        predictedWeapon = ItemId.None;
        predictedSequence = 0;
    }

    // 射击与换弹共用同一递增操作序号。
    internal ulong NextRequest() => ++RequestId;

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
    private bool IsEquipped(ItemId id) => role != null && role.IsActive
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
}
