using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 一份布局只建一次占格索引。规则校验、容器查询和界面边线都读取同一种结果。
    public sealed class LoadoutGrid
    {
        public const int MaxColumns = 5;
        private static bool IsSupportedCoordinate(Vector2Int coordinate) => coordinate.x >= 0
            && coordinate.x < MaxColumns && coordinate.y >= 0 && coordinate.y < int.MaxValue;

        private readonly IReadOnlyList<Vector2Int> cells;
        private readonly HashSet<Vector2Int> valid = new HashSet<Vector2Int>();
        private readonly Dictionary<Vector2Int, string> occupied = new Dictionary<Vector2Int, string>();

        private LoadoutGrid(IReadOnlyList<Vector2Int> cells) => this.cells = cells;

        public int OccupiedCount => occupied.Count;
        public bool ContainsCell(Vector2Int cell) => valid.Contains(cell);
        internal bool TryGetId(Vector2Int cell, out string id) => occupied.TryGetValue(cell, out id);

        internal static bool TryRectangle(Vector2Int size, out IReadOnlyList<Vector2Int> cells, out string error)
        {
            cells = null;
            error = null;
            if (size.x < 1 || size.x > MaxColumns || size.y < 1 || (long)size.x * size.y > int.MaxValue)
            {
                error = "容器列数必须在 1 到 5 之间，行数须为正数且总格数不能超出索引范围。";
                return false;
            }
            var result = new Vector2Int[size.x * size.y];
            for (int y = 0; y < size.y; y++)
            for (int x = 0; x < size.x; x++)
                result[y * size.x + x] = new Vector2Int(x, y);
            cells = result;
            return true;
        }

        internal static bool TryCreate(IReadOnlyList<Vector2Int> cells, out LoadoutGrid grid, out string error)
        {
            grid = new LoadoutGrid(cells);
            error = null;
            foreach (var cell in cells)
            {
                if (IsSupportedCoordinate(cell) && grid.valid.Add(cell)) continue;
                error = "容器有效格坐标无效或重复，列坐标必须在 0 到 4 之间。";
                grid = null;
                return false;
            }
            return true;
        }

        // id 为空时仅探测。写入只用于新建的候选索引，校验失败即丢弃整份索引。
        internal bool TryFit(Vector2Int origin, Vector2Int size, out string error, string id = null)
        {
            if (size.x < 1 || size.y < 1 || origin.x < 0 || origin.y < 0 ||
                (long)origin.x + size.x > MaxColumns || (long)origin.y + size.y > int.MaxValue ||
                (long)size.x * size.y > valid.Count)
            {
                error = "物品占地超出容器边界或容量。";
                return false;
            }
            for (int y = 0; y < size.y; y++)
            for (int x = 0; x < size.x; x++)
            {
                var cell = origin + new Vector2Int(x, y);
                if (!valid.Contains(cell)) { error = "物品覆盖无效格或超出容器边界。"; return false; }
                if (id == null ? occupied.ContainsKey(cell) : !occupied.TryAdd(cell, id))
                { error = "物品占地重叠。"; return false; }
            }
            error = null;
            return true;
        }

        // 快捷存取先在整个容器内找原朝向，退件和恢复则优先靠前的格子。
        internal IEnumerable<(Vector2Int origin, bool turned)> FindSpace(Vector2Int size, bool allowRotation, bool preferOrientation)
        {
            bool rotate = allowRotation && size.x != size.y;
            var turned = new Vector2Int(size.y, size.x);
            foreach (var cell in cells)
            {
                if (TryFit(cell, size, out _)) yield return (cell, false);
                if (rotate && !preferOrientation && TryFit(cell, turned, out _)) yield return (cell, true);
            }
            if (rotate && preferOrientation)
                foreach (var cell in cells)
                    if (TryFit(cell, turned, out _)) yield return (cell, true);
        }
    }
}
