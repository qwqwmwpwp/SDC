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
        [Tooltip("可选运行物品模板；未配置时仍支持展示与移动。")][SerializeField] private ItemManifest itemManifest;
        [SerializeField, Tooltip("此显示定义专用的手持模型；留空使用清单的手持模型。")]
        private GameObject heldPrefab;
        public ItemManifest Manifest => itemManifest;
        public string DefinitionId => string.IsNullOrWhiteSpace(definitionId) ? name : definitionId;
        public ContainerKind ContainerType => containerType;
        public Sprite Icon => icon;
        // 生成库存条目，同时保留本定义为当前外观指定的手持模型。
        public ItemDisplayData Create(string id, Vector2Int origin, int count = 1, BackpackContainerData storage = null,
            RuntimeItem runtimeItem = null, bool createRuntime = true)
        {
            if (runtimeItem == null && createRuntime && itemManifest != null)
                runtimeItem = itemManifest.CreateRuntimeItem(LoadoutRuntimeItems.SharedItemIds.Next(), count);
            Vector2Int dimensions = runtimeItem == null ? size : new Vector2Int(runtimeItem.Size.X, runtimeItem.Size.Y);
            return new ItemDisplayData(id, origin, dimensions, icon, count, displayName, containerType,
                itemManifest != null ? itemManifest.ItemType : itemType, equipmentType, storage, DefinitionId, runtimeItem: runtimeItem,
                heldPrefab: heldPrefab ? heldPrefab : itemManifest ? itemManifest.HeldPrefab : null);
        }
    }
}
