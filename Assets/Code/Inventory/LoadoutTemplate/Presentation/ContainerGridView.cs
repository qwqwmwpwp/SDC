using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>管理显示格子池和物品视图，按已通过校验的投影刷新布局与放置反馈。</summary>
    [Serializable]
    internal sealed class ContainerGridView
    {
        [Tooltip("格线直接绘制在物品层上，颜色由该图形控制。")]
        [SerializeField] private LoadoutFrame gridLines;
        [SerializeField, Min(0.5f)] private float outerLineWidth = 2f;
        [SerializeField, Min(0.5f)] private float innerLineWidth = 1.5f;
        private readonly List<CellUI> cellPool = new List<CellUI>();
        private readonly List<Rect> borders = new List<Rect>();
        private IReadOnlyList<Vector2Int> coordinates = Array.Empty<Vector2Int>();
        private readonly Dictionary<string, ItemViewUI> itemViews = new Dictionary<string, ItemViewUI>(StringComparer.Ordinal);
        private readonly Vector3[] extentCorners = new Vector3[4];

        internal bool HasPlacementPreview { get; private set; }
        internal bool HasGridLines => gridLines != null;

        /// <summary>取消各物品视图正在进行的交互。</summary>
        internal void CancelInteractions()
        {
            foreach (ItemViewUI view in itemViews.Values)
                if (view != null) view.CancelInteraction();
        }

        /// <summary>隐藏格子和物品，保留池和物品视图供下次绑定复用。</summary>
        internal void Hide()
        {
            foreach (ItemViewUI view in itemViews.Values)
                if (view != null) view.gameObject.SetActive(false);
            foreach (CellUI cell in cellPool)
                if (cell != null) cell.gameObject.SetActive(false);
            if (gridLines) gridLines.enabled = false;
            coordinates = Array.Empty<Vector2Int>();
        }

        /// <summary>先绑定有效格坐标与尺寸，再将物品视图放到对应占格。</summary>
        internal void Render(ContainerUI owner, ContainerGridLayout layout, IReadOnlyList<Vector2Int> shape,
            ContainerDisplayProjection projection, CellUI cellPrefab, ItemViewUI itemPrefab)
        {
            ApplyShape(owner, layout, shape, cellPrefab);
            DrawBorders(layout, projection);
            RefreshItems(owner, layout, projection.Items, itemPrefab);
        }

        /// <summary>按快照顺序重新绑定格子池，并更新网格与主体尺寸。</summary>
        private void ApplyShape(ContainerUI owner, ContainerGridLayout layout, IReadOnlyList<Vector2Int> shape, CellUI cellPrefab)
        {
            while (cellPool.Count < shape.Count)
                cellPool.Add(UnityEngine.Object.Instantiate(cellPrefab, layout.GridRoot));
            coordinates = shape;
            int width = 0, height = 0;
            for (int i = 0; i < cellPool.Count; i++)
            {
                CellUI cell = cellPool[i];
                bool active = i < shape.Count;
                if (active)
                {
                    Vector2Int coordinate = shape[i];
                    cell.Bind(owner);
                    ContainerGridLayout.SetRect(cell.RectTransform, layout.ToPixel(coordinate), layout.CellSize);
                    cell.SetFeedback(CellFeedback.Normal);
                    width = Math.Max(width, coordinate.x + 1);
                    height = Math.Max(height, coordinate.y + 1);
                }
                if (cell.gameObject.activeSelf != active) cell.gameObject.SetActive(active);
            }
            Vector2 extent = layout.GetItemPixelSize(new Vector2Int(width, height));
            ContainerGridLayout.SetRect(layout.ItemLayer, Vector2.zero, extent);
            layout.ApplyExtent(owner, extent, extentCorners);
            layout.ItemLayer.SetAsLastSibling();
        }

        // 所有格线共用一张网格。物品在其上方，跨格物品只露出自己的整框。
        private void DrawBorders(ContainerGridLayout layout, ContainerDisplayProjection projection)
        {
            borders.Clear();
            float outer = outerLineWidth, inner = innerLineWidth;
            // 网格行号向下增加，转换到 UI 时才翻转 Y 轴。
            var nextRow = new Vector2Int(0, 1);
            for (int i = 0; i < coordinates.Count; i++)
            {
                var cell = coordinates[i];
                var p = layout.ToPixel(cell);
                var next = layout.ToPixel(cell + Vector2Int.one);
                bool right = projection.ContainsCell(cell + Vector2Int.right);
                bool below = projection.ContainsCell(cell + nextRow);
                float rightEdge = p.x + layout.CellSize.x, bottomEdge = p.y - layout.CellSize.y;
                float endX = right ? next.x : rightEdge, endY = below ? next.y : bottomEdge;

                // 共享边由左格或上格画在间隙中心，缺邻格的边向内封口。
                if (!projection.ContainsCell(cell + Vector2Int.left))
                    borders.Add(new Rect(p.x, endY, outer, p.y - endY));
                if (!projection.ContainsCell(cell - nextRow))
                    borders.Add(new Rect(p.x, p.y - outer, endX - p.x, outer));
                borders.Add(new Rect(right ? (rightEdge + next.x - inner) * .5f : rightEdge - outer,
                    endY, right ? inner : outer, p.y - endY));
                borders.Add(new Rect(p.x, below ? (bottomEdge + next.y - inner) * .5f : bottomEdge,
                    endX - p.x, below ? inner : outer));
            }
            gridLines.SetSegments(borders);
            gridLines.enabled = borders.Count > 0;
        }

        /// <summary>复用当前快照仍包含的物品视图，并移除已消失的编号。</summary>
        private void RefreshItems(ContainerUI owner, ContainerGridLayout layout,
            IReadOnlyDictionary<string, ItemDisplaySnapshot> items, ItemViewUI itemPrefab)
        {
            var removed = new List<string>();
            foreach (KeyValuePair<string, ItemViewUI> entry in itemViews)
                if (!items.ContainsKey(entry.Key)) removed.Add(entry.Key);
            foreach (string id in removed)
            {
                if (itemViews[id] != null)
                {
                    itemViews[id].gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(itemViews[id].gameObject);
                }
                itemViews.Remove(id);
            }
            foreach (ItemDisplaySnapshot item in items.Values)
            {
                if (!itemViews.TryGetValue(item.Id, out ItemViewUI view) || view == null)
                {
                    view = UnityEngine.Object.Instantiate(itemPrefab, layout.ItemLayer);
                    itemViews[item.Id] = view;
                }
                PlaceItem(owner, layout, view, item);
                if (!view.gameObject.activeSelf) view.gameObject.SetActive(true);
            }
        }

        /// <summary>用当前投影恢复拖拽物品的父节点、位置、朝向和交互状态。</summary>
        internal void RestoreItem(ContainerUI owner, ContainerGridLayout layout, ItemDisplaySnapshot item)
        {
            if (!itemViews.TryGetValue(item.Id, out var view) || !view) return;
            PlaceItem(owner, layout, view, item);
            view.SetDragState(false);
        }

        /// <summary>共用快照的尺寸和朝向，将物品定位到物品层。</summary>
        private static void PlaceItem(ContainerUI owner, ContainerGridLayout layout, ItemViewUI view, ItemDisplaySnapshot item)
        {
            if (view.transform.parent != layout.ItemLayer) view.transform.SetParent(layout.ItemLayer, false);
            Vector2 size = layout.GetItemPixelSize(item.Size);
            ContainerGridLayout.SetRect(view.RectTransform, layout.ToPixel(item.Origin), size);
            view.Bind(owner, item, size);
        }

        /// <summary>刷新有效格上的放置结果，并清除新占格范围外的反馈。</summary>
        internal void ShowPlacement(PlacementPreview preview)
        {
            HasPlacementPreview = true;
            CellFeedback feedback = preview.Allowed ? CellFeedback.Allowed : CellFeedback.Blocked;
            // 只遍历已存在的有效格，空洞既不生成格子，也不成为射线目标。
            for (int i = 0; i < coordinates.Count; i++)
            {
                long x = (long)coordinates[i].x - preview.Origin.x;
                long y = (long)coordinates[i].y - preview.Origin.y;
                bool covered = x >= 0 && y >= 0 && x < preview.Size.x && y < preview.Size.y;
                cellPool[i].SetFeedback(covered ? feedback : CellFeedback.Normal);
            }
        }

        /// <summary>清除上一次放置预览的格子反馈。</summary>
        internal void ClearFeedback()
        {
            if (!HasPlacementPreview) return;
            HasPlacementPreview = false;
            for (int i = 0; i < coordinates.Count; i++)
                if (cellPool[i]) cellPool[i].SetFeedback(CellFeedback.Normal);
        }
    }
}
