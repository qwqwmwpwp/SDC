using System;
using System.Collections.Generic;
using System.IO;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    [CreateAssetMenu(menuName = "RPG4/Loadout Template/Item Definition")]
    public sealed class LoadoutItemDefinition : ScriptableObject
    {
        [Tooltip("物品定义的稳定编号，留空时使用资产名称。")]
        [SerializeField] private string definitionId;
        [SerializeField] private string displayName;
        [SerializeField] private Vector2Int size = Vector2Int.one;
        [SerializeField] private Sprite icon;
        [SerializeField] private BackpackTag itemType;
        [SerializeField] private BackpackTag equipmentType;
        [SerializeField] private ContainerKind containerType;
        [SerializeField, Tooltip("仅储物容器使用。物品在外部网格的占地仍由 size 决定。")]
        private ContainerLayoutMode layoutMode = ContainerLayoutMode.Rectangle;
        [SerializeField] private Vector2Int gridSize = new Vector2Int(LoadoutGrid.MaxColumns, 3);
        [SerializeField] private Vector2Int[] validCells = Array.Empty<Vector2Int>();
        [Tooltip("可选运行物品模板；未配置时仍支持展示与移动。")][SerializeField] private ItemManifest itemManifest;
        [SerializeField, Tooltip("此显示定义专用的手持模型；留空使用清单的手持模型。")]
        private ItemModel heldModel;
        public ItemManifest Manifest => itemManifest;
        public string DefinitionId => string.IsNullOrWhiteSpace(definitionId) ? name : definitionId;
        public ContainerKind ContainerType => containerType;
        public Sprite Icon => icon;
        public string DisplayName => displayName ?? string.Empty;
        public ItemModel HeldModel => heldModel;
        internal BackpackTag ItemType => itemManifest ? itemManifest.ItemType : itemType;
        internal BackpackTag EquipmentType => equipmentType;

        // 仓库、地图和读档共用定义的格形。保留真实容量，让解码在创建内容物前拒绝超限清单。
        private IReadOnlyList<Vector2Int> shape;
        private IReadOnlyList<Vector2Int> StorageShape => shape ??= BuildShape();
        internal int StorageCapacity => StorageShape.Count;
        private void OnValidate() => shape = null;

        private IReadOnlyList<Vector2Int> BuildShape()
        {
            // 随身清单按单字节编码坐标，临时地面分区不受此限制。
            if (layoutMode == ContainerLayoutMode.Rectangle)
            {
                if (gridSize.y > byte.MaxValue + 1) throw new InvalidDataException("储物区高度超出存档范围。");
                if (!LoadoutGrid.TryRectangle(gridSize, out var cells, out string reason)) throw new InvalidDataException(reason);
                return cells;
            }
            if (layoutMode == ContainerLayoutMode.Coordinates)
            {
                if (validCells == null || Array.Exists(validCells, cell => cell.y > byte.MaxValue))
                    throw new InvalidDataException("储物格纵坐标超出存档范围。");
                return validCells;
            }
            throw new InvalidDataException("储物容器应使用矩形或显式有效格。");
        }

        internal BackpackContainerData CreateStorage(string bodyId, IEnumerable<InventoryEntry> contents)
        {
            if (!BackpackContainerData.TryCreate(bodyId + "/grid", containerType, icon, StorageShape,
                contents, out var storage, out string error)) throw new InvalidDataException(error);
            return storage;
        }

        // 生成库存条目，同时保留本定义为当前外观指定的手持模型。
        internal InventoryEntry Create(string id, Vector2Int origin, int count = 1, BackpackContainerData storage = null,
            RuntimeItem runtimeItem = null, bool createRuntime = true)
        {
            if (runtimeItem == null && createRuntime && itemManifest != null)
                runtimeItem = itemManifest.CreateRuntimeItem(LoadoutRuntimeItems.SharedItemIds.Next(), count);
            Vector2Int dimensions = runtimeItem == null ? size : InventoryEntry.RuntimeSize(runtimeItem);
            var key = runtimeItem == null ? id ?? string.Empty : LoadoutRuntimeItems.Key(runtimeItem.ItemId);
            return new InventoryEntry(this, key, origin, dimensions, count, storage, runtimeItem);
        }
    }
}
