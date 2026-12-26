using System;
using System.Collections.Generic;
using System.IO;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 恢复仅作用于尚未绑定角色的清单。候选准备失败时，原有整备和仓库都保持不变。
    public sealed partial class LoadoutKit
    {
        // 只恢复原先穿戴的口袋。若已经在大厅卸入仓库，不再凭空发放一个新本体。
        private void EnsurePocket(RoleLoadoutController template)
        {
            if (Items[LoadoutSlotId.Pocket] != null || template.GetRoleSlot(LoadoutSlotId.Pocket)?.Item == null) return;
            var controller = template.RequireSlot(LoadoutSlotId.Pocket).containerController;
            var definition = controller.BodyDefinition;
            string id = "bag@" + Guid.NewGuid().ToString("N");
            if (!controller.TryBuildShape(out var shape, out var error) ||
                !BackpackContainerData.TryCreate(id + "/grid", ContainerKind.Pocket, definition.Icon, shape,
                    Array.Empty<ItemDisplayData>(), out var storage, out error))
                throw new InvalidDataException(error);
            Items[LoadoutSlotId.Pocket] = definition.Create(id, Vector2Int.zero, storage: storage);
        }

        // 只扣已知被他人带出的原物。装配、整包转移和换弹不会让其余物品跟着父件一起丢失。
        public static LoadoutKit Recover(RoleLoadoutController role, LootSource[] pages,
            IReadOnlyList<ItemDisplayData> returns, HashSet<string> excluded = null)
        {
            var kit = RestoreArchive(role, Capture(role, pages, returns));
            var displaced = kit.pending;
            if (excluded != null)
            {
                foreach (var slot in LoadoutSlots.All)
                {
                    var root = kit.Items[slot];
                    if (root == null) continue;
                    if (root.Storage == null)
                    {
                        kit.Items[slot] = Filter(root);
                        continue;
                    }

                    bool remove = excluded.Contains(root.Id);
                    var remaining = new List<ItemDisplayData>();
                    foreach (var item in root.Storage.Items)
                    {
                        var kept = Filter(item);
                        if (kept != null) (remove ? displaced : remaining).Add(kept);
                    }
                    if (remove) kit.Items[slot] = null;
                    else if (root.Storage.TryPrepare(remaining, out var prepared, out var error))
                        root.Storage.Commit(prepared);
                    else throw new InvalidDataException(error);
                }
            }

            displaced.Sort((a, b) => (b.Size.x * b.Size.y).CompareTo(a.Size.x * a.Size.y));
            displaced.RemoveAll(item => kit.TryReturn(role, item));
            return kit;

            ItemDisplayData Filter(ItemDisplayData entry)
            {
                bool keep = !excluded.Contains(entry.Id);
                Separate(entry.RuntimeItem, keep);
                return keep ? entry.WithRuntime(entry.RuntimeItem) : null;
            }

            // 只断开归属不同的父子边，保留其余装配树及原弹量、耐久。
            void Separate(RuntimeItem parent, bool keep)
            {
                if (parent == null || parent.Assembly.InstalledChildren.Count == 0) return;
                var children = new List<KeyValuePair<string, RuntimeItem>>(parent.Assembly.InstalledChildren);
                foreach (var pair in children)
                {
                    var child = pair.Value;
                    bool childKept = !excluded.Contains(RuntimeKey(child.ItemId));
                    Separate(child, childKept);
                    if (childKept == keep) continue;
                    parent.Assembly.SetChild(pair.Key, null);
                    if (!childKept) continue;
                    if (!role.TryDefinition(child, out var definition))
                        throw new InvalidDataException("待归还的配件缺少物品定义。");
                    displaced.Add(definition.Create(RuntimeKey(child.ItemId), Vector2Int.zero, runtimeItem: child));
                }
            }
        }

        // 不占用已经穿戴的槽位。空装备槽优先，不能安放的条目仍保留在本地待领清单。
        private bool TryReturn(RoleLoadoutController role, ItemDisplayData item)
        {
            foreach (var slot in LoadoutSlots.All)
            {
                if (slot.HasStorage() || Items[slot] != null || !role.RequireSlot(slot).rule.Accepts(item, out _)) continue;
                Items[slot] = item.Place(Vector2Int.zero, false);
                return true;
            }
            foreach (var slot in LoadoutSlots.All)
                if (Items[slot]?.Storage is { } bag && Place(bag)) return true;
            foreach (var page in Warehouse)
                if (Place(page.Sections[0].GridEndpoint.Data)) return true;
            return false;

            bool Place(BackpackContainerData grid)
            {
                foreach (var cell in grid.ValidCells)
                {
                    if (grid.TryGetItemAt(cell, out _)) continue;
                    if (TryAt(item.At(cell)) || item.Size.x != item.Size.y &&
                        TryAt(item.Place(cell, !item.Rotated))) return true;
                }
                return false;

                bool TryAt(ItemDisplayData candidate)
                {
                    var current = new List<ItemDisplayData>(grid.Items) { candidate };
                    if (!grid.TryPrepare(current, out var prepared, out _)) return false;
                    grid.Commit(prepared);
                    return true;
                }
            }
        }
    }
}
