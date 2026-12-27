using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 从角色模板读取一次。库存、档案解码和重连均不保存场景组件或指向组件的回调。
    public sealed class LoadoutSetup
    {
        internal sealed class Slot
        {
            internal readonly LoadoutSlotId Id;
            internal readonly LoadoutSlotRule Rule;
            private readonly LoadoutItemDefinition initialItem;
            private readonly string initialItemId;
            private readonly ContainerInitialContent[] contents;

            internal Slot(RoleSlotTemplate source)
            {
                Id = source.slotId;
                Rule = source.rule;
                initialItemId = source.initialItemId;
                var bag = source.containerController;
                if (Id.HasStorage() != (bag != null))
                    throw new InvalidDataException("角色的储物槽与初始配置不一致。");
                initialItem = bag ? bag.BodyDefinition : source.initialItem;
                contents = bag ? bag.InitialContents : Array.Empty<ContainerInitialContent>();
                if (!initialItem && contents.Length != 0)
                    throw new InvalidDataException("空槽不能配置初始内装。");
            }

            // 对已还原的实物直接检查，避免为了试放一个物品再次遍历内装和装配树。
            internal bool Accepts(InventoryEntry item, out string reason)
            {
                bool accepted = Rule.GetConstraint().AcceptsSlot(Id.Layout().Container, item.ContainerType,
                    item.HasMatchingStorage, item.Definition.ItemType, item.Definition.EquipmentType, out var failure);
                reason = failure.Reason;
                return accepted;
            }

            internal InventoryEntry CreateInitial(LoadoutCatalog catalog, string prefix)
            {
                if (!initialItem) return null;
                var id = prefix + "/" + (string.IsNullOrWhiteSpace(initialItemId) ? "item" : initialItemId);
                var items = contents.Length == 0 ? null : new List<InventoryEntry>(contents.Length);
                foreach (var entry in contents)
                {
                    if (entry == null || !entry.definition || entry.definition.ContainerType != ContainerKind.None)
                        throw new InvalidDataException("容器初始内装需要有效的非容器物品。");
                    items.Add(catalog.CreateItem(entry.definition, id + "/content/" + items.Count, entry.origin, entry.count));
                }
                return catalog.CreateItem(initialItem, id, Vector2Int.zero, 1, items);
            }
        }

        internal readonly Slot[] Slots;
        internal readonly LoadoutSlotId Selection;
        public LoadoutCatalog Catalog { get; }

        internal LoadoutSetup(LoadoutCatalog catalog, LoadoutSlotId selection, RoleSlotTemplate[] templates)
        {
            if (!catalog || !catalog.ManifestCatalog || !selection.Layout().IsWeapon)
                throw new InvalidDataException("缺少物品目录或初始选槽无效。");
            if (templates == null || templates.Length != LoadoutSlots.All.Count)
                throw new InvalidDataException("角色装备模板需要完整的槽位配置。");
            var ids = new HashSet<LoadoutSlotId>();
            var containers = new HashSet<BackpackContainerController>();
            Catalog = catalog;
            Selection = selection;
            Slots = new Slot[templates.Length];
            for (int i = 0; i < templates.Length; i++)
            {
                var slot = templates[i];
                if (slot == null || !LoadoutSlots.IsKnown(slot.slotId) || !ids.Add(slot.slotId) || !slot.rule ||
                    (slot.containerController && !containers.Add(slot.containerController)))
                    throw new InvalidDataException("角色槽位配置缺失、重复或规则无效。");
                Slots[i] = new Slot(slot);
            }
        }

        internal Slot RequireSlot(LoadoutSlotId id)
        {
            foreach (var slot in Slots)
                if (slot.Id == id) return slot;
            throw new InvalidDataException("未知装备槽。");
        }
    }
}
