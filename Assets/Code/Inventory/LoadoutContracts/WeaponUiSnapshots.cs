using RPG4.Backpack.Items;

namespace RPG4.LoadoutContracts
{
    /// <summary>将本地或网络投影中的物品转换为武器界面的展示数据。</summary>
    public static class WeaponUiSnapshots
    {
        public static WeaponUiItem Describe(RuntimeItem item, ItemManifestCatalog catalog = null)
        {
            if (item == null) return null;
            string name = item.ItemType.Name;
            if (catalog != null && catalog.TryGet(item.ItemType, out ItemManifest manifest) && manifest != null) name = manifest.name;
            return new WeaponUiItem(item.ItemId, name, item.GetFragment<ImageFragment>()?.Icon, item.StackCount);
        }
    }
}
