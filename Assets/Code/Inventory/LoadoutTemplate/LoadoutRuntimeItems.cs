using System.Collections.Generic;
using RPG4.Backpack.Items;

namespace RPG4.LoadoutTemplate
{
    /// <summary>管理运行物品的身份，并为库存事务复制物品树。</summary>
    internal static class LoadoutRuntimeItems
    {
        internal static ItemIdGenerator SharedItemIds { get; } = new ItemIdGenerator();
        // 子件被单独取走后也用同一格式与出战原物建立对应。
        internal const string Prefix = "runtime/";
        internal static string Key(ItemId id) =>
            Prefix + id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        internal static bool TryClone(RuntimeItem item, ItemManifestCatalog catalog, out RuntimeItem clone, out string error)
        {
            clone = null;
            if (item == null || catalog == null || !catalog.TryGet(item.ItemType, out ItemManifest manifest))
            { error = "运行物品缺少授权清单。"; return false; }
            if (!RuntimeItemSnapshotCodec.TryCapture(item, out RuntimeItemSnapshot snapshot, out error)
                || !manifest.TryRestoreRuntimeItem(snapshot, catalog, out clone, out error)) return false;
            var revisions = new Dictionary<ItemId, RuntimeItem>();
            foreach (RuntimeItem node in ItemAssemblyTraversal.Enumerate(item)) revisions.Add(node.ItemId, node);
            foreach (RuntimeItem node in ItemAssemblyTraversal.Enumerate(clone))
                if (revisions.TryGetValue(node.ItemId, out RuntimeItem old)) node.RestoreRevisions(old.Revision, old.StructureRevision);
            return true;
        }
    }
}
