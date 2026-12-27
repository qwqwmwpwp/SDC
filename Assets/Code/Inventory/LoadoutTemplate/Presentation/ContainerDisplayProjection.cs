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

        // 只为本次快照建索引。失败时整个候选投影丢弃，已展示的数据不会被部分覆盖。
        internal static bool TryFromSnapshot(ContainerDisplaySnapshot snapshot, out ContainerDisplayProjection next, out string error)
        {
            next = new ContainerDisplayProjection();
            if (!snapshot.TryGetGrid(out next.grid, out error)) return false;
            foreach (var item in snapshot.Items) next.items.Add(item.Id, item);
            return true;
        }
    }
}
