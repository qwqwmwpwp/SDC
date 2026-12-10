using System.Collections.Generic;
using RPG4.Backpack.Items;

namespace RPG4.LoadoutTemplate
{
    /// <summary>管理运行物品的身份与预占，并为库存事务复制物品树。</summary>
    public static class LoadoutRuntimeItems
    {
        public static ItemIdGenerator SharedItemIds { get; } = new ItemIdGenerator();
        private static readonly HashSet<ItemId> reserved = new HashSet<ItemId>();
        internal static void Reserve(ItemId id) => reserved.Add(id);
        internal static void Release(ItemId id) => reserved.Remove(id);
        // 有预占时才遍历装配子树，检查根物品和所有配件。
        internal static bool IsReserved(RuntimeItem item)
        {
            if (item == null || reserved.Count == 0) return false;
            foreach (RuntimeItem node in ItemAssemblyTraversal.Enumerate(item))
                if (reserved.Contains(node.ItemId)) return true;
            return false;
        }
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

    /// <summary>效果在全部库存候选准备完成后提交；失败也须可以回滚，Publish 不得重入提交。</summary>
    public interface IReservedConsumeEffect
    {
        bool TryCommit(out string error);
        void Rollback();
        void Publish();
    }
}
