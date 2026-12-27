using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace RPG4.Backpack.Items
{
    /// <summary>每个物品的唯一装配子树；槽标识仅在当前父物品内寻址。</summary>
    public sealed class ItemAssemblyState
    {
        private readonly RuntimeItem owner;
        private readonly SortedDictionary<string, RuntimeItem> children = new SortedDictionary<string, RuntimeItem>(StringComparer.Ordinal);
        private readonly ReadOnlyDictionary<string, RuntimeItem> readOnlyChildren;
        private readonly IReadOnlyList<ItemSlotDefinition> slots;
        public IReadOnlyDictionary<string, RuntimeItem> InstalledChildren => readOnlyChildren;
        public IReadOnlyList<ItemSlotDefinition> Slots => slots;
        internal ItemAssemblyState(RuntimeItem owner)
        {
            this.owner = owner;
            readOnlyChildren = new ReadOnlyDictionary<string, RuntimeItem>(children);
            slots = owner.GetFragment<ItemAssemblyDefinitionFragment>()?.Slots ?? Array.Empty<ItemSlotDefinition>();
        }
        public RuntimeItem GetChild(string slotId) => slotId != null && children.TryGetValue(slotId, out RuntimeItem item) ? item : null;
        public ItemSlotDefinition GetSlot(string slotId)
        {
            foreach (ItemSlotDefinition slot in slots) if (string.Equals(slot.SlotId, slotId, StringComparison.Ordinal)) return slot;
            return null;
        }
        // 结合槽允许表和武器定义校验候选装配件。
        public bool CanAccept(string slotId, RuntimeItem child, ItemManifestCatalog catalog)
        {
            ItemSlotDefinition slot = GetSlot(slotId);
            if (slot == null || child == null || child.StackCount != 1 || !slot.Allows(child.ItemType)) return false;
            // 武器弹匣仍必须满足弹种与弹匣型号规则；普通物品槽只使用模板允许表。
            if (owner.WeaponState != null && slotId == ItemAssemblySlots.Magazine)
                return FirearmAmmoRules.AcceptsMagazine(owner.WeaponState.Definition, child.MagazineState, catalog);
            if (owner.WeaponState != null && slotId == ItemAssemblySlots.Muzzle)
                return child.GetFragment<AttachmentDefinitionFragment>() != null;
            return true;
        }
        internal void SetChild(string slotId, RuntimeItem item)
        {
            if (GetSlot(slotId) == null) throw new ArgumentException("物品没有该装配槽。", nameof(slotId));
            RuntimeItem previous = GetChild(slotId);
            if (ReferenceEquals(previous, item)) return;
            if (item != null)
            {
                if (item.ParentItem != null || item.RootOwner != null) throw new InvalidOperationException("子物品必须先从原归属移除。");
                for (RuntimeItem ancestor = owner; ancestor != null; ancestor = ancestor.ParentItem)
                    if (ReferenceEquals(ancestor, item)) throw new InvalidOperationException("装配不能形成循环。");
            }
            if (previous != null) { previous.ParentItem = null; children.Remove(slotId); }
            if (item != null) { children.Add(slotId, item); item.ParentItem = owner; }
            owner.AdvanceStateRevision(false);
        }
    }

    public static class ItemAssemblyTraversal
    {
        // 独立草稿的编号和版本可能相同，逐个核对父槽、物品类型和实例。
        public static bool SameStructure(RuntimeItem first, RuntimeItem second)
        {
            if (ReferenceEquals(first, second)) return true;
            if (first == null || second == null || first.ItemId != second.ItemId || first.ItemType != second.ItemType ||
                first.Assembly.InstalledChildren.Count != second.Assembly.InstalledChildren.Count) return false;
            foreach (var pair in first.Assembly.InstalledChildren)
                if (!SameStructure(pair.Value, second.Assembly.GetChild(pair.Key))) return false;
            return true;
        }

        public static IEnumerable<RuntimeItem> Enumerate(RuntimeItem root, bool includeRoot = true)
        {
            if (root == null) yield break;
            // 单个物品无需为装配树分配引用和编号查重集合。
            if (root.Assembly.InstalledChildren.Count == 0)
            {
                if (includeRoot) yield return root;
                yield break;
            }
            var seen = new HashSet<RuntimeItem>();
            var ids = new HashSet<ulong>();
            foreach (RuntimeItem item in Walk(root, 0, seen, ids))
                if (includeRoot || !ReferenceEquals(item, root)) yield return item;
        }
        private static IEnumerable<RuntimeItem> Walk(RuntimeItem item, int depth, HashSet<RuntimeItem> seen, HashSet<ulong> ids)
        {
            if (item == null || depth > RuntimeItemSnapshot.MaxDepth || !seen.Add(item) || seen.Count > RuntimeItemSnapshot.MaxTreeItems
                || item.ItemId.IsValid && !ids.Add(item.ItemId.Value)) throw new InvalidOperationException("物品树含环、重复标识或超限。");
            yield return item;
            foreach (RuntimeItem child in item.Assembly.InstalledChildren.Values)
                foreach (RuntimeItem descendant in Walk(child, depth + 1, seen, ids)) yield return descendant;
        }
        public static bool TryFind(RuntimeItem root, ItemId itemId, out RuntimeItem item)
        {
            item = null;
            if (!itemId.IsValid) return false;
            foreach (RuntimeItem candidate in Enumerate(root)) if (candidate.ItemId == itemId) { item = candidate; return true; }
            return false;
        }
    }
}
