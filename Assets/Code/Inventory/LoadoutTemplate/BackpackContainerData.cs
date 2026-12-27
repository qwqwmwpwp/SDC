using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>独立储物数据。格子形状、占用和物品实例由此持有。</summary>
    public sealed class BackpackContainerData
    {
        internal sealed class PreparedContents
        {
            internal readonly Dictionary<string, InventoryEntry> ById = new Dictionary<string, InventoryEntry>(StringComparer.Ordinal);
            internal LoadoutGrid Grid;
            internal IReadOnlyList<InventoryEntry> Items;
        }
        private PreparedContents contents;
        private BackpackContainerData(string id, ContainerKind kind, Sprite icon,
            List<Vector2Int> shape, bool rejectContainers)
        {
            Id = id; Kind = kind; Icon = icon; RejectContainers = rejectContainers;
            ValidCells = shape.AsReadOnly();
        }
        public string Id { get; }
        public ContainerKind Kind { get; }
        public Sprite Icon { get; }
        public bool RejectContainers { get; }
        public int Revision { get; private set; }
        public IReadOnlyList<Vector2Int> ValidCells { get; }
        public IReadOnlyList<InventoryEntry> Items => contents.Items;
        public bool IsValidCell(Vector2Int coordinate) => contents.Grid.ContainsCell(coordinate);
        public bool TryGetItem(string id, out InventoryEntry item)
        { item = null; return id != null && contents.ById.TryGetValue(id, out item); }
        public bool TryGetItemAt(Vector2Int coordinate, out InventoryEntry item)
        { item = null; return contents.Grid.TryGetId(coordinate, out string id) && contents.ById.TryGetValue(id, out item); }
        public static bool TryCreate(string id, ContainerKind kind, Sprite icon,
            IEnumerable<Vector2Int> validCells, IEnumerable<InventoryEntry> items,
            out BackpackContainerData data, out string error, bool rejectContainers = true)
        {
            data = null; error = null;
            if (string.IsNullOrWhiteSpace(id) || (int)kind < (int)ContainerKind.None || (int)kind > (int)ContainerKind.SafeBox)
                return Fail("容器编号或类别无效。", out error);
            if (validCells == null) return Fail("未提供容器有效格。", out error);
            var candidate = new BackpackContainerData(id, kind, icon, new List<Vector2Int>(validCells), rejectContainers);
            if (!candidate.TryPrepare(items, out PreparedContents prepared, out error)) return false;
            candidate.contents = prepared; data = candidate; return true;
        }
        internal bool TryPrepare(IEnumerable<InventoryEntry> items, out PreparedContents prepared, out string error)
        {
            var ordered = new List<InventoryEntry>(items ?? Array.Empty<InventoryEntry>());
            prepared = null;
            var snapshot = new ContainerSnapshot(Id, Kind, Icon, validCells: ValidCells, rejectContainers: RejectContainers);
            if (!LoadoutOperations.Validate(snapshot, ordered, out error, out var grid)) return false;
            prepared = new PreparedContents { Grid = grid, Items = ordered.AsReadOnly() };
            foreach (InventoryEntry item in ordered) prepared.ById.Add(item.Id, item);
            return true;
        }
        internal IEnumerable<InventoryEntry> FreePlacements(InventoryEntry item) => Placements(contents.Grid, item, true);

        private static IEnumerable<InventoryEntry> Placements(LoadoutGrid grid, InventoryEntry item, bool allowRotation)
        {
            foreach (var (origin, turned) in grid.FindSpace(item.Size, allowRotation, false))
                yield return item.Place(origin, item.Rotated ^ turned);
        }

        // 使用事务副本中的实际装配尺寸。取件、挪枪、退件会逐步改变占用，不能读提交前的格子。
        internal static IEnumerable<InventoryEntry> FreePlacements(IReadOnlyList<Vector2Int> cells,
            IReadOnlyList<InventoryEntry> current, InventoryEntry item, bool allowRotation = true)
        {
            if (!LoadoutGrid.TryCreate(cells, out var grid, out _)) yield break;
            foreach (var entry in current)
            {
                var placed = entry.RuntimeItem == null ? entry : entry.WithRuntime(entry.RuntimeItem);
                if (!grid.TryFit(placed.Origin, placed.Size, out _, placed.Id)) yield break;
            }
            foreach (var candidate in Placements(grid, item, allowRotation)) yield return candidate;
        }

        internal void Commit(PreparedContents prepared) { contents = prepared; Revision++; }
        internal void RestoreRevision(int revision) => Revision = revision;
        private static bool Fail(string message, out string error) { error = message; return false; }
    }
}
