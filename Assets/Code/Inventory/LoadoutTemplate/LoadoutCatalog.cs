using System;
using System.Collections.Generic;
using System.IO;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 大厅、战场与副本共用同一套可恢复的定义，不依赖某个角色初始穿戴了什么。
    [CreateAssetMenu(menuName = "RPG4/Loadout Template/Catalog")]
    public sealed class LoadoutCatalog : ScriptableObject
    {
        [SerializeField] private ItemManifestCatalog manifestCatalog;
        [SerializeField, Tooltip("按物品类型选用的默认定义，供改装候选及拆卸退件使用。同一类型只登记一次。")]
        private LoadoutItemDefinition[] assemblyDefinitions = Array.Empty<LoadoutItemDefinition>();
        [SerializeField, Tooltip("仅按定义编号还原的物品，例如储物容器和同一清单的其他外观。")]
        private LoadoutItemDefinition[] otherDefinitions = Array.Empty<LoadoutItemDefinition>();
        private Dictionary<string, LoadoutItemDefinition> byId;
        private Dictionary<BackpackTag, LoadoutItemDefinition> byType;

        public ItemManifestCatalog ManifestCatalog => manifestCatalog;
        public IReadOnlyList<LoadoutItemDefinition> AssemblyDefinitions => assemblyDefinitions;

        private void OnValidate()
        {
            byId = null;
            byType = null;
        }

        private void EnsureIndex()
        {
            if (byId != null) return;
            if (!manifestCatalog) throw new InvalidDataException("未配置物品清单目录。");
            var ids = new Dictionary<string, LoadoutItemDefinition>(StringComparer.Ordinal);
            var defaults = new Dictionary<BackpackTag, LoadoutItemDefinition>();
            foreach (var definition in assemblyDefinitions)
            {
                Register(definition);
                if (!definition.Manifest || !defaults.TryAdd(definition.Manifest.ItemType, definition))
                    throw new InvalidDataException($"默认物品定义缺少清单或类型重复：{definition.DefinitionId}");
            }
            foreach (var definition in otherDefinitions) Register(definition);
            byType = defaults;
            byId = ids;

            void Register(LoadoutItemDefinition definition)
            {
                if (!definition || string.IsNullOrWhiteSpace(definition.DefinitionId))
                    throw new InvalidDataException("物品目录包含空定义或空编号。");
                if (!ids.TryAdd(definition.DefinitionId, definition))
                    throw new InvalidDataException($"物品定义编号重复：{definition.DefinitionId}");
                var manifest = definition.Manifest;
                if (manifest && (!manifestCatalog.TryGet(manifest.ItemType, out var registered) || registered != manifest))
                    throw new InvalidDataException($"物品清单未登记或类型不一致：{definition.DefinitionId}");
            }
        }

        public LoadoutItemDefinition ResolveDefinition(string id)
        {
            EnsureIndex();
            if (id != null && byId.TryGetValue(id, out var definition)) return definition;
            throw new InvalidDataException("库存找不到物品定义 " + id);
        }

        public bool TryDefinition(RuntimeItem runtime, out LoadoutItemDefinition definition)
        {
            EnsureIndex();
            definition = null;
            return runtime != null && byType.TryGetValue(runtime.ItemType, out definition);
        }

        // 只有新建实物才分配容器内格。副本按收到的内容还原，观察者不会凭空获得空包。
        public InventoryEntry CreateItem(LoadoutItemDefinition definition, string id, Vector2Int origin,
            int count = 1, IEnumerable<InventoryEntry> contents = null)
        {
            if (!definition || definition != ResolveDefinition(definition.DefinitionId) || count < 1)
                throw new ArgumentException("需要已登记的物品定义和正整数数量。");
            if (definition.ContainerType == ContainerKind.None)
            {
                if (contents != null) throw new ArgumentException("普通物品不能持有储物内容。");
                return definition.Create(id, origin, count);
            }
            if (count != 1 || definition.Manifest)
                throw new ArgumentException("储物容器必须是独立本体且不能堆叠。");
            if (string.IsNullOrWhiteSpace(id)) id = "bag@" + Guid.NewGuid().ToString("N");
            var storage = definition.CreateStorage(id, contents);
            return definition.Create(id, origin, storage: storage);
        }
    }
}
