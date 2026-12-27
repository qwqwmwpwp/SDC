using System;
using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    // 保留资产中的数值，0 曾用于由界面预置格子决定形状。
    public enum ContainerLayoutMode { Rectangle = 1, Coordinates = 2 }
    public enum ContainerKind { None = 0, ChestRig = 1, Pocket = 2, Backpack = 3, SafeBox = 4 }
    // 序列化编号同时用于预制体与已保存的十槽装备数据。
    public enum LoadoutSlotId
    {
        ChestRig = 0, Pocket = 1, Backpack = 2, SafeBox = 3, Helmet = 4, BodyArmor = 5,
        SecondaryWeapon = 6, MeleeWeapon = 7, PrimaryWeapon1 = 8, PrimaryWeapon2 = 9
    }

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

        internal static readonly IReadOnlyList<LoadoutSlotId> All = Array.AsReadOnly((LoadoutSlotId[])Enum.GetValues(typeof(LoadoutSlotId)));
    }
}
