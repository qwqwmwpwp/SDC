using RPG4.Backpack.Items;

namespace RPG4.Backpack.Equipment
{
    // 定义枪械读取弹药目录、选择弹匣和提交库存事务的边界。
    public interface IFirearmInventory
    {
        ItemManifestCatalog Catalog { get; }

        // 查询当前持有武器能否消耗有效的一发。
        bool CanFire(ItemId weaponId);

        // 查询角色是否持有可申请换弹的非空兼容弹匣。
        bool HasCompatibleMagazine(RuntimeItem weapon);

        // 按装弹量选择第一只可完成交换的候选，并固定本次换弹身份。
        bool TrySelectReloadMagazine(RuntimeItem weapon, out ItemId magazineId);

        // 原子交换指定枪支上的弹匣。
        bool TryExchangeMagazine(ItemId weaponId, ItemId magazineId, out string error);

        // 从指定枪的弹匣将一发装入枪膛。
        bool TryChamberRound(ItemId weaponId, out string error);

        // 原子消耗本发弹药，返回从同一工作副本取得的射击结果。
        bool TryConsumeShot(ItemId weaponId, out ConsumedRound round, out string error);
    }
}
