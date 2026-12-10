using System;
using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    // 描述装备槽在库存、手持选择和尸体战利品中的用途。
    public readonly struct LoadoutSlotLayout
    {
        public readonly ContainerKind Container;
        public readonly LootSectionKind? Loot;
        public readonly bool DropBody, IsWeapon;
        internal bool IsLootStorage => Container != ContainerKind.None && Loot.HasValue;

        // 将槽位固定为一种储物和掉落规则。
        internal LoadoutSlotLayout(ContainerKind container, LootSectionKind? loot, bool dropBody = false, bool weapon = false)
        {
            Container = container;
            Loot = loot;
            DropBody = dropBody;
            IsWeapon = weapon;
        }
    }

    // 按槽位身份维护共享规则，序列化编号独立于规则分组。
    public static class LoadoutSlots
    {
        // 返回指定槽位的储物、手持和掉落方式。
        public static LoadoutSlotLayout Layout(this LoadoutSlotId id) => id switch
        {
            LoadoutSlotId.ChestRig => new LoadoutSlotLayout(ContainerKind.ChestRig, LootSectionKind.ChestRig, dropBody: true),
            LoadoutSlotId.Pocket => new LoadoutSlotLayout(ContainerKind.Pocket, LootSectionKind.Pocket),
            LoadoutSlotId.Backpack => new LoadoutSlotLayout(ContainerKind.Backpack, LootSectionKind.Backpack, dropBody: true),
            LoadoutSlotId.SafeBox => new LoadoutSlotLayout(ContainerKind.SafeBox, null),
            LoadoutSlotId.Helmet or LoadoutSlotId.BodyArmor => new LoadoutSlotLayout(ContainerKind.None, LootSectionKind.Equipment),
            LoadoutSlotId.SecondaryWeapon or LoadoutSlotId.MeleeWeapon or LoadoutSlotId.PrimaryWeapon1 or LoadoutSlotId.PrimaryWeapon2
                => new LoadoutSlotLayout(ContainerKind.None, LootSectionKind.Equipment, weapon: true),
            _ => default
        };

        // 在配置和解码入口识别有定义的槽位，包括保留在角色身上的保险箱。
        public static bool IsKnown(LoadoutSlotId id)
        {
            var layout = id.Layout();
            return layout.Container != ContainerKind.None || layout.Loot.HasValue;
        }

        // 查询库存槽是否拥有独立储物端点。
        public static bool HasStorage(this LoadoutSlotId id) => id.Layout().Container != ContainerKind.None;

        // 检查分区能否携带本体，物品与实际储物类别由数据端核对。
        internal static bool CanDropBody(LootSectionKind section)
        {
            foreach (var id in All)
            {
                var layout = id.Layout();
                if (layout.Loot == section && layout.DropBody) return true;
            }
            return false;
        }

        internal static readonly IReadOnlyList<LoadoutSlotId> All = Array.AsReadOnly((LoadoutSlotId[])Enum.GetValues(typeof(LoadoutSlotId)));
    }
}
