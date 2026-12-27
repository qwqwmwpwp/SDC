using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 一次操作的工作副本。由调用方提供本次允许访问的槽和网格，不持有角色或界面。
    internal sealed partial class InventoryWorkspace
    {
        private readonly LoadoutCatalog catalog;
        private readonly Dictionary<ILoadoutEndpoint, ContainerSnapshot> original = new();
        private readonly Dictionary<ILoadoutEndpoint, List<InventoryEntry>> items = new();
        private readonly HashSet<RuntimeItem> clonedRoots = new();
        internal PreparedLoadoutOperation Prepared { get; } = new();
        private LoadoutSlotEndpoint equippedSlot;
        private ItemId equippedId;
        internal InventoryWorkspace(LoadoutCatalog catalog) => this.catalog = catalog;

        internal void AddEquipped(LoadoutSlotEndpoint slot, ItemId id)
        {
            equippedSlot = slot;
            equippedId = id;
            Add(slot);
        }

        internal void Add(ILoadoutEndpoint endpoint)
        {
            ContainerSnapshot snapshot = endpoint.Snapshot;
            Prepared.Observe(endpoint, snapshot);
            original.Add(endpoint, snapshot);
            items.Add(endpoint, new List<InventoryEntry>(snapshot.Items));
        }

        // 只有装填和改动枪内状态才查子件。独立物品直接按根编号定位，不遍历每棵装配树。
        internal RuntimeItem Find(ItemId id) => Locate(id, true, out _);
        internal RuntimeItem FindRoot(ItemId id, out (ILoadoutEndpoint endpoint, int index) position) =>
            Locate(id, false, out position);

        private RuntimeItem Locate(ItemId id, bool includeChildren, out (ILoadoutEndpoint endpoint, int index) position)
        {
            position = default;
            if (!id.IsValid) return null;
            foreach (var pair in items)
            for (int i = 0; i < pair.Value.Count; i++)
            {
                var root = pair.Value[i].RuntimeItem;
                if (root == null) continue;
                if (root.ItemId == id)
                {
                    position = (pair.Key, i);
                    return EditAt(pair.Key, i);
                }
                if (!includeChildren || root.Assembly.InstalledChildren.Count == 0 ||
                    !ItemAssemblyTraversal.TryFind(root, id, out var child)) continue;
                if (clonedRoots.Contains(root)) return child;
                ItemAssemblyTraversal.TryFind(EditAt(pair.Key, i), id, out child);
                return child;
            }
            return null;
        }

        private RuntimeItem EditAt(ILoadoutEndpoint endpoint, int index)
        {
            var list = items[endpoint];
            var entry = list[index];
            if (clonedRoots.Contains(entry.RuntimeItem)) return entry.RuntimeItem;
            if (!LoadoutRuntimeItems.TryClone(entry.RuntimeItem, catalog.ManifestCatalog, out var copy, out var error))
                throw new InvalidOperationException(error);
            clonedRoots.Add(copy);
            list[index] = entry.WithRuntime(copy);
            return copy;
        }

        // 下标只用于本次定位后的立即写入。取走后仅保留原坐标，不能用旧下标访问更新后的列表。
        internal Vector2Int TakeAt((ILoadoutEndpoint endpoint, int index) position)
        {
            var list = items[position.endpoint];
            var origin = list[position.index].Origin;
            list.RemoveAt(position.index);
            return origin;
        }

        internal void Deduct((ILoadoutEndpoint endpoint, int index) position, int count)
        {
            var item = items[position.endpoint][position.index].RuntimeItem;
            if (count == item.StackCount) TakeAt(position);
            else
            {
                item.SetStackCount(item.StackCount - count);
                item.AdvanceStateRevision(false);
            }
        }

        internal bool TryPlace(RuntimeItem runtime, ILoadoutEndpoint preferred, Vector2Int origin,
            out ILoadoutEndpoint destination, out string error, IEnumerable<ILoadoutEndpoint> order = null)
        {
            destination = null;
            error = null;
            if (!catalog.TryDefinition(runtime, out LoadoutItemDefinition definition)) { error = "卸下物品缺少显示定义。"; return false; }
            InventoryEntry display = definition.Create(null, origin, runtime.StackCount, runtimeItem: runtime);
            // 取件腾出的原格优先于其他容器，横放腾出的狭长位置也能接回同规格退件。
            if (preferred != null && (TryPlaceAt(preferred, display, origin) ||
                display.Size.x != display.Size.y && TryPlaceAt(preferred, display.WithRotation(!display.Rotated), origin)))
            {
                destination = preferred;
                return true;
            }
            foreach (var endpoint in order ?? items.Keys)
            {
                if (original[endpoint].IsSlot) continue;
                foreach (var candidate in BackpackContainerData.FreePlacements(original[endpoint].ValidCells, items[endpoint], display))
                {
                    if (!TryPlaceAt(endpoint, candidate, candidate.Origin)) continue;
                    destination = endpoint;
                    return true;
                }
            }
            error = "角色容器没有可容纳卸下物品的空位。";
            return false;
        }
        private bool TryPlaceAt(ILoadoutEndpoint endpoint, InventoryEntry display, Vector2Int origin)
        {
            if (!items.ContainsKey(endpoint) || original[endpoint].IsSlot) return false;
            var candidate = new List<InventoryEntry>();
            foreach (InventoryEntry current in items[endpoint])
                candidate.Add(current.RuntimeItem == null ? current : current.WithRuntime(current.RuntimeItem));
            candidate.Add(display.At(origin));
            if (!LoadoutOperations.Validate(original[endpoint], candidate, out _)) return false;
            items[endpoint] = candidate; return true;
        }

        internal bool TryPrepare(out string error)
        {
            error = null;
            var identities = new HashSet<ItemId>();
            foreach (var pair in items)
            {
                var current = new List<InventoryEntry>();
                foreach (InventoryEntry item in pair.Value)
                {
                    current.Add(item.RuntimeItem == null ? item : item.WithRuntime(item.RuntimeItem));
                    if (item.RuntimeItem == null) continue;
                    foreach (RuntimeItem node in ItemAssemblyTraversal.Enumerate(item.RuntimeItem))
                    {
                        if (node.ItemId.IsValid && identities.Add(node.ItemId)) continue;
                        error = "角色物品树有重复或无效运行标识。";
                        return false;
                    }
                }
                if (!ContentsChanged(pair.Key, current)) continue;
                if (!Prepared.TryWrite(pair.Key, current, out var failure))
                {
                    error = failure.Reason;
                    return false;
                }
            }
            return true;
        }
        // 对成功修改的手持工作副本直接识别版本差异，其余事务按原内容比较。
        private bool ContentsChanged(ILoadoutEndpoint endpoint, List<InventoryEntry> current)
        {
            var before = original[endpoint].Items;
            if (current.Count != before.Count) return true;
            if (endpoint == equippedSlot && current.Count == 1)
            {
                RuntimeItem prior = before[0].RuntimeItem;
                RuntimeItem candidate = current[0].RuntimeItem;
                if (prior != null && candidate != null && prior.ItemId == equippedId &&
                    candidate.ItemId == equippedId && clonedRoots.Contains(candidate) &&
                    candidate.Revision != prior.Revision)
                    return true;
            }
            for (int i = 0; i < current.Count; i++)
                if (!Same(current[i], before[i])) return true;
            return false;
        }

        private static bool Same(InventoryEntry first, InventoryEntry second)
        {
            if (first.Id != second.Id || first.Count != second.Count || first.Origin != second.Origin || first.Size != second.Size
                || first.Rotated != second.Rotated || first.Storage != second.Storage || first.DefinitionId != second.DefinitionId) return false;
            if (ReferenceEquals(first.RuntimeItem, second.RuntimeItem)) return true;
            if (first.RuntimeItem == null || second.RuntimeItem == null) return false;
            return RuntimeItemSnapshotCodec.TryCapture(first.RuntimeItem, out RuntimeItemSnapshot a, out _)
                && RuntimeItemSnapshotCodec.TryCapture(second.RuntimeItem, out RuntimeItemSnapshot b, out _) && a.Equals(b);
        }
    }
}
