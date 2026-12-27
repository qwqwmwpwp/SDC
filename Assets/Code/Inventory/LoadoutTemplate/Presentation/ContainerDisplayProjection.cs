using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>复用已验证的占格索引，按物品编号更新对应视图。</summary>
    internal sealed class ContainerDisplayProjection
    {
        internal static readonly ContainerDisplayProjection Empty = new ContainerDisplayProjection();
        private readonly Dictionary<string, ItemDisplaySnapshot> items =
            new Dictionary<string, ItemDisplaySnapshot>(StringComparer.Ordinal);

        private LoadoutGrid grid;
        internal int OccupiedCount => grid?.OccupiedCount ?? 0;
        internal bool ContainsCell(Vector2Int coordinate) => grid?.ContainsCell(coordinate) == true;
        internal IReadOnlyDictionary<string, ItemDisplaySnapshot> Items => items;

        // 直接使用这批物品在提交或接收副本时得到的占格，只建立显示查找表。
        internal static bool TryFromSnapshot(ContainerDisplaySnapshot snapshot, out ContainerDisplayProjection next, out string error)
        {
            next = new ContainerDisplayProjection { grid = snapshot.Grid };
            if (next.grid == null) { error = "容器快照缺少网格。"; return false; }
            error = null;
            foreach (var item in snapshot.Items) next.items.Add(item.Id, item);
            return true;
        }
    }
}
