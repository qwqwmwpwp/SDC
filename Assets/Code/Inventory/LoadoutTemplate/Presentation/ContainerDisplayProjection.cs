using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>校验快照中的有效格和占格，按物品编号索引已确认的内容。</summary>
    internal sealed class ContainerDisplayProjection
    {
        internal static readonly ContainerDisplayProjection Empty = new ContainerDisplayProjection();
        private readonly HashSet<Vector2Int> validCells = new HashSet<Vector2Int>();
        private readonly HashSet<Vector2Int> occupied = new HashSet<Vector2Int>();
        private readonly Dictionary<string, ItemDisplaySnapshot> items =
            new Dictionary<string, ItemDisplaySnapshot>(StringComparer.Ordinal);

        internal int OccupiedCount => occupied.Count;
        internal IReadOnlyDictionary<string, ItemDisplaySnapshot> Items => items;

        // 只为本次快照建索引。失败时整个候选投影丢弃，已展示的数据不会被部分覆盖。
        internal static bool TryFromSnapshot(ContainerDisplaySnapshot snapshot, out ContainerDisplayProjection next, out string error)
        {
            next = new ContainerDisplayProjection();
            if (snapshot.ValidCells == null) return Fail("容器数据快照必须提供有效格坐标。", out error);
            foreach (var cell in snapshot.ValidCells)
                if (!BackpackContainerData.IsSupportedCoordinate(cell) || !next.validCells.Add(cell))
                    return Fail("快照有效格坐标无效或重复，列坐标必须在 0 到 4 之间。", out error);

            foreach (var item in snapshot.Items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Id) || !next.items.TryAdd(item.Id, item))
                    return Fail("物品快照不能包含空物品、空编号或重复编号。", out error);
                if (!next.TryOccupy(item, snapshot.RejectContainers, out error)) return false;
            }
            error = null;
            return true;
        }

        /// <summary>检查物品数量、容器限制以及旋转后占地是否覆盖空闲有效格。</summary>
        private bool TryOccupy(ItemDisplaySnapshot item, bool rejectContainers, out string error)
        {
            error = null;
            Vector2Int origin = item.Origin;
            Vector2Int size = item.Size;
            if (item.Count < 1) return Fail("物品编号或显示数量无效。", out error);
            if (rejectContainers && item.IsContainer) return Fail("容器内部禁止存放任何容器。", out error);
            if (size.x < 1 || size.y < 1 || origin.x < 0 || origin.y < 0
                || (long)origin.x + size.x > BackpackContainerData.MaxColumns || (long)origin.y + size.y > int.MaxValue
                || (long)size.x * size.y > validCells.Count)
                return Fail("物品超出有效格范围。", out error);
            for (int y = 0; y < size.y; y++)
            for (int x = 0; x < size.x; x++)
            {
                Vector2Int coordinate = origin + new Vector2Int(x, y);
                if (!validCells.Contains(coordinate)) return Fail("物品覆盖了无效格或容器边界。", out error);
                if (!occupied.Add(coordinate)) return Fail("目标格已有其他物品。", out error);
            }
            return true;
        }

        /// <summary>查询当前布局是否包含指定格。</summary>
        internal bool ContainsCell(Vector2Int coordinate) => validCells.Contains(coordinate);

        /// <summary>返回候选布局或物品被拒绝的原因。</summary>
        private static bool Fail(string message, out string error) { error = message; return false; }
    }
}
