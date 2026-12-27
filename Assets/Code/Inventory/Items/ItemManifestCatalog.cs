using System;
using System.Collections.Generic;
using UnityEngine;
using RPG4.Backpack.Core;

namespace RPG4.Backpack.Items
{
    /// <summary>物品清单目录：把物品类型标签映射到清单，供运行时按类型恢复物品；匹配为标签整串序数相等、不做层级展开，同一标签只保留第一条并给出警告，目录以资产形式显式登记、只读查询，不依赖场景或 Resources 查找。</summary>
    [CreateAssetMenu(fileName = "ItemManifestCatalog", menuName = "RPG4/Backpack/Item Manifest Catalog", order = 11)]
    public sealed class ItemManifestCatalog : ScriptableObject
    {
        [Tooltip("按物品类型标签登记的清单；同一标签只取第一条。")]
        [SerializeField]
        private List<ItemManifest> manifests = new List<ItemManifest>();

        [NonSerialized] private Dictionary<string, ItemManifest> lookup; // 标签 → 清单 的惰性查找表。

        public int Count => manifests == null ? 0 : manifests.Count; // 已登记的清单数量。

        /// <summary>已登记的清单（只读；枚举顺序即登记顺序）。</summary>
        public IReadOnlyList<ItemManifest> Manifests
        {
            get
            {
                if (manifests == null) return Array.Empty<ItemManifest>();
                return manifests;
            }
        }

        /// <summary>按物品类型标签查找清单；空标签或非法标签一律返回 false。</summary>
        public bool TryGet(BackpackTag itemType, out ItemManifest manifest)
        {
            manifest = null;
            if (itemType.IsEmpty) return false;
            if (!itemType.IsValid) return false;

            BuildLookupIfNeeded();
            return lookup.TryGetValue(itemType.Name, out manifest);
        }

        // 修改目录时让下一次查询根据 Inspector 中的登记重建索引。
        private void OnValidate() => lookup = null;

        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        internal static void Warn(string message) => Debug.LogWarning("[库存] " + message);

        /// <summary>按需重建标签查找表，仅保留每个标签的第一条有效登记。</summary>
        private void BuildLookupIfNeeded()
        {
            if (lookup != null) return;
            lookup = new Dictionary<string, ItemManifest>(StringComparer.Ordinal);
            if (manifests == null) return;
            for (int i = 0; i < manifests.Count; i++)
            {
                ItemManifest manifest = manifests[i];
                if (!manifest || !manifest.ItemType.IsValid)
                {
                    Warn($"清单目录 Manifests[{i}] 为空或类型标签非法，已跳过。");
                    continue;
                }
                if (!lookup.TryAdd(manifest.ItemType.Name, manifest))
                    Warn($"物品类型 '{manifest.ItemType.Name}' 重复登记，只保留第一条。");
            }
        }
    }
}
