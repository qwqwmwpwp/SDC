using System.Collections.Generic;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public sealed partial class RoleLoadoutController
    {
        internal IReadOnlyList<LoadoutItemDefinition> AssemblyDefinitions => runtimeItemDefinitions;

        internal bool TryGunsmith(RuntimeItem draft, LootSource[] pages, bool preview, bool relocate, Vector2Int? preferredOrigin,
            out Vector2Int? suggestion, out string summary, out string error)
        {
            Vector2Int? destination = null;
            string details = string.Empty;
            bool success = ExecuteRuntime(work => work.Assemble(draft, pages, relocate, preferredOrigin, out destination, out details),
                out error, preview, warehouse: pages);
            suggestion = destination;
            summary = details;
            return success;
        }

        private sealed partial class RuntimeWorkspace
        {
            // 仅大厅改装传入本地档案的仓库。所有参与页都进入依赖复核，战斗事务仍只收集随身装备。
            internal void AddWarehouse(LootSource[] pages)
            {
                foreach (var page in pages) Add(page.Sections[0].Grid);
            }

            // 草稿只指定编号和装配关系。弹序、膛弹、耐久与其他数值一律来自库存工作副本。
            internal string Assemble(RuntimeItem draft, LootSource[] pages, bool relocate, Vector2Int? preferredOrigin,
                out Vector2Int? suggestion, out string summary)
            {
                suggestion = null;
                summary = string.Empty;
                var endpoint = RootEndpoint(draft.ItemId);
                var weapon = RootDisplay(draft.ItemId);
                if (weapon?.RuntimeItem?.WeaponState == null) return "枪械已不在原库存。";
                var selected = new HashSet<ItemId>();
                foreach (var node in ItemAssemblyTraversal.Enumerate(draft)) selected.Add(node.ItemId);
                var parts = new Dictionary<ItemId, RuntimeItem>();
                var removed = new List<(RuntimeItem part, RuntimeItem parent, string slot)>();
                var vacancies = new Dictionary<ItemId, (ILoadoutEndpoint endpoint, Vector2Int origin)>();

                // 在原快照上查来源，工作副本先腾空所有取件格，再算枪身和退件占格。
                foreach (var pair in original)
                foreach (var display in pair.Value.Items)
                {
                    var source = display.RuntimeItem;
                    if (source == null || source.WeaponState != null && source.ItemId != draft.ItemId) continue;
                    if (!ContainsSelected(source, selected)) continue;
                    if (LoadoutRuntimeItems.IsReserved(source)) return "枪械或配件正被占用。";
                    var copy = Find(source.ItemId);
                    Detach(copy, selected, parts, removed);
                    if (copy.ItemId == draft.ItemId || !selected.Contains(copy.ItemId)) continue;
                    vacancies.Add(copy.ItemId, (pair.Key, display.Origin));
                    RemoveRoot(copy.ItemId);
                }
                if (parts.Count != selected.Count) return "所需配件已不在库存。";
                var gun = parts[draft.ItemId];
                if (!AssembleChildren(gun, draft, parts)) return "配件不兼容或缺少必要部件。";
                var nodes = new List<RuntimeItem>(ItemAssemblyTraversal.Enumerate(gun));
                if (!ItemAssemblyRules.TryValidateConflicts(nodes, out _, out _, out string reason)) return reason;

                Vector2Int? moved = null;
                if (!original[endpoint].IsSlot)
                {
                    var built = weapon.WithRuntime(gun);
                    RemoveRoot(gun.ItemId);
                    if (!TryPlaceAt(endpoint, built, preferredOrigin ?? built.Origin))
                    {
                        if (preferredOrigin.HasValue) return "所选位置不可用，请检查物品边界和占格。";
                        foreach (var cell in original[endpoint].ValidCells)
                        {
                            if (!TryPlaceAt(endpoint, built, cell)) continue;
                            moved = cell;
                            break;
                        }
                        if (!moved.HasValue) return $"当前容器没有 {built.Size.x}×{built.Size.y} 的连续空位。";
                    }
                }

                if (removed.Count > 0 && !ReturnParts(removed, vacancies, endpoint, pages, out summary))
                {
                    // 枪身能放下也可能挤占退件所需的连续格，允许玩家改选另一处。
                    if (!relocate && !original[endpoint].IsSlot) suggestion = moved ?? weapon.Origin;
                    return "退件空间不足，请调整枪械位置或整理库存。";
                }
                if (moved.HasValue && !relocate)
                {
                    suggestion = moved;
                    return "改装后原位空间不足，请确认新位置。";
                }
                return null;
            }

            private bool ReturnParts(List<(RuntimeItem part, RuntimeItem parent, string slot)> removed,
                Dictionary<ItemId, (ILoadoutEndpoint endpoint, Vector2Int origin)> vacancies,
                ILoadoutEndpoint weapon, LootSource[] pages, out string summary)
            {
                summary = string.Empty;
                var order = new List<ILoadoutEndpoint>();
                var labels = new Dictionary<ILoadoutEndpoint, string>();
                if (original[weapon].IsWarehouse) order.Add(weapon);
                for (int i = 0; i < pages.Length; i++)
                {
                    var grid = pages[i].Sections[0].Grid;
                    if (grid != weapon) order.Add(grid);
                    labels[grid] = $"仓库第 {i + 1} 页";
                }
                foreach (var slot in role.Configuration)
                {
                    var bag = slot.containerController;
                    if (!bag || !items.ContainsKey(bag)) continue;
                    order.Add(bag);
                    labels[bag] = role.GetRoleSlot(slot.slotId).Item.Name;
                }

                // 同槽换件优先用新件空出的格子。其余先放大件，优先留在仓库。
                var counts = new Dictionary<ILoadoutEndpoint, int>();
                removed.Sort((a, b) => (b.part.Size.X * b.part.Size.Y).CompareTo(a.part.Size.X * a.part.Size.Y));
                foreach (var (part, parent, slot) in removed)
                {
                    var replacement = parent.Assembly.GetChild(slot);
                    vacancies.TryGetValue(replacement?.ItemId ?? ItemId.None, out var preferred);
                    if (!TryPlace(part, preferred.endpoint, preferred.origin, out var placed, out _, order)) return false;
                    counts.TryGetValue(placed, out int count);
                    counts[placed] = count + 1;
                }
                var locations = new List<string>();
                foreach (var pair in counts) locations.Add($"{labels[pair.Key]} ×{pair.Value}");
                summary = "退件至 " + string.Join("、", locations);
                return true;
            }

            private static bool ContainsSelected(RuntimeItem source, HashSet<ItemId> selected)
            {
                if (selected.Contains(source.ItemId)) return true;
                foreach (var child in source.Assembly.InstalledChildren.Values)
                    if (ContainsSelected(child, selected)) return true;
                return false;
            }

            // 保留未被选中的整棵子树。例如直接卸下镜座，原本装在上面的瞄具随镜座一起返回。
            private static void Detach(RuntimeItem source, HashSet<ItemId> selected,
                Dictionary<ItemId, RuntimeItem> parts, List<(RuntimeItem part, RuntimeItem parent, string slot)> removed)
            {
                bool keep = selected.Contains(source.ItemId);
                if (keep) parts.Add(source.ItemId, source);
                foreach (var slot in source.Assembly.Slots)
                {
                    var child = source.Assembly.GetChild(slot.SlotId);
                    if (child == null) continue;
                    Detach(child, selected, parts, removed);
                    bool take = selected.Contains(child.ItemId);
                    if (!keep && !take) continue;
                    source.Assembly.SetChild(slot.SlotId, null);
                    if (!take) removed.Add((child, source, slot.SlotId));
                }
            }

            private bool AssembleChildren(RuntimeItem parent, RuntimeItem plan, Dictionary<ItemId, RuntimeItem> parts)
            {
                foreach (var pair in plan.Assembly.InstalledChildren)
                {
                    var child = parts[pair.Value.ItemId];
                    if (!parent.Assembly.CanAccept(pair.Key, child, role.manifestCatalog) ||
                        !AssembleChildren(child, pair.Value, parts)) return false;
                    parent.Assembly.SetChild(pair.Key, child);
                }
                foreach (var slot in parent.Assembly.Slots)
                    if (slot.Required && parent.Assembly.GetChild(slot.SlotId) == null) return false;
                return true;
            }
        }
    }
}
