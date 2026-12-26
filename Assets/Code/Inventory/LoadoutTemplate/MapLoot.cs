using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 地图只提供物品定义，由出战模板核对可恢复性、容器形状与弹匣兼容性。
    public sealed partial class RoleLoadoutController
    {
        public const string ExtractionPassType = "GameItems.Consumables.ExtractionPass";

        public ItemDisplayData CreateMapItem(LoadoutItemDefinition definition, int count, LoadoutItemDefinition magazine)
        {
            if (!definition || definition != ResolveDefinition(definition.DefinitionId) || count < 1)
                throw new ArgumentException("物资点需要有效的物品定义和数量。");
            if (definition.ContainerType != ContainerKind.None)
            {
                if (count != 1 || magazine || definition.ContainerType is ContainerKind.SafeBox or ContainerKind.Pocket)
                    throw new ArgumentException("物资点只能投放独立的常规容器。");
                foreach (var slot in slots)
                {
                    var controller = slot.containerController;
                    if (!controller || controller.BodyDefinition != definition) continue;
                    string id = "bag@" + Guid.NewGuid().ToString("N");
                    if (!controller.TryBuildShape(out var shape, out string error) ||
                        !BackpackContainerData.TryCreate(id + "/grid", definition.ContainerType, definition.Icon,
                            shape, null, out var storage, out error))
                        throw new InvalidOperationException(error);
                    return definition.Create(id, Vector2Int.zero, storage: storage);
                }
                throw new ArgumentException("物资点容器缺少对应的角色储物布局。");
            }

            var item = definition.Create(null, Vector2Int.zero, count);
            var runtime = item.RuntimeItem ?? throw new ArgumentException("物资点物品缺少运行清单。");
            if (!magazine) return item;
            // 弹匣初始装填量取清单。首发从同一弹匣送入枪膛，拾取后即可开火。
            var child = magazine.Create(null, Vector2Int.zero).RuntimeItem;
            var weapon = runtime.WeaponState;
            if (weapon == null || !runtime.Assembly.CanAccept(ItemAssemblySlots.Magazine, child, manifestCatalog))
                throw new ArgumentException("物资点武器与弹匣不兼容。");
            runtime.Assembly.SetChild(ItemAssemblySlots.Magazine, child);
            if (!FirearmAmmoRules.CanChamber(weapon, manifestCatalog))
                throw new ArgumentException("物资点武器无法上膛。");
            weapon.ApplyRuntime(weapon.Durability, child.MagazineState.RemoveFirst(), weapon.ShotSequence);
            return item.WithRuntime(runtime);
        }

        // 复用装备装箱，整包独立成区；取空后不留下可写的地图仓库。
        public static LootSource CreateMapLoot(List<ItemDisplayData> items)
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
