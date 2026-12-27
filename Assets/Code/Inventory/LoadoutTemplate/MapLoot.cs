using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public static class LoadoutItemTypes
    {
        public const string ExtractionPass = "GameItems.Consumables.ExtractionPass";
    }

    // 地图只决定投放条件和武器初始供弹。定义与储物形状来自公共目录。
    public static class MapLoot
    {
        public static InventoryEntry CreateItem(LoadoutCatalog catalog, LoadoutItemDefinition definition,
            int count, LoadoutItemDefinition magazine)
        {
            if (!definition || definition.ContainerType is ContainerKind.SafeBox or ContainerKind.Pocket ||
                definition.ContainerType != ContainerKind.None && magazine)
                throw new ArgumentException("物资点需要有效的物品或独立的常规容器。");
            var item = catalog.CreateItem(definition, null, Vector2Int.zero, count);
            if (item.IsContainer) return item;
            var runtime = item.RuntimeItem ?? throw new ArgumentException("物资点物品缺少运行清单。");
            if (!magazine) return item;
            // 弹匣初始装填量取清单。首发从同一弹匣送入枪膛，拾取后即可开火。
            var child = catalog.CreateItem(magazine, null, Vector2Int.zero).RuntimeItem;
            var weapon = runtime.WeaponState;
            if (weapon == null || !runtime.Assembly.CanAccept(ItemAssemblySlots.Magazine, child, catalog.ManifestCatalog))
                throw new ArgumentException("物资点武器与弹匣不兼容。");
            runtime.Assembly.SetChild(ItemAssemblySlots.Magazine, child);
            if (!FirearmAmmoRules.CanChamber(weapon, catalog.ManifestCatalog))
                throw new ArgumentException("物资点武器无法上膛。");
            weapon.ApplyRuntime(weapon.Durability, child.MagazineState.RemoveFirst(), weapon.ShotSequence);
            return item.WithRuntime(runtime);
        }

        // 复用装备装箱，整包独立成区；取空后不留下可写的地图仓库。
        public static LootSource Pack(List<InventoryEntry> items)
        {
            var source = new LootSource();
            var loose = items.FindAll(item => !item.IsContainer);
            if (!source.TryAddPacked(LootSectionKind.FixedGrid, loose, out string error))
                throw new InvalidOperationException(error);
            foreach (var item in items)
                if (item.IsContainer) source.Add(LootSectionKind.GroundStorage, item.Storage, item);
            source.Activate();
            return source;
        }
    }
}
