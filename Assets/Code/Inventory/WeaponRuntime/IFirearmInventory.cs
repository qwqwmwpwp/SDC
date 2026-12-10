using RPG4.Backpack.Items;

namespace RPG4.Backpack.Equipment
{
    // 定义枪械读取弹药目录、选择弹匣和提交库存事务的边界。
    public interface IFirearmInventory
    {
        ItemManifestCatalog Catalog { get; }

        // 查询当前持有武器能否消耗有效的一发。
        bool CanFire(ItemId weaponId);

        // 查找兼容弹匣，实际进入换弹时再预检完整交换和旧弹匣的放置。
        bool TrySelectMagazine(RuntimeItem weapon, bool checkPlacement, out ItemId magazineId);

        // 原子交换指定枪支上的弹匣。
        bool TryExchangeMagazine(ItemId weaponId, ItemId magazineId, out string error);

        // 从指定枪的弹匣将一发装入枪膛。
        bool TryChamberRound(ItemId weaponId, out string error);

        // 原子消耗本发弹药，返回从同一工作副本取得的射击结果。
        bool TryConsumeShot(ItemId weaponId, out ConsumedRound round, out string error);
    }
}
