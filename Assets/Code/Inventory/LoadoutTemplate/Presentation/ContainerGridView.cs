using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>按快照中的有效格和物品编号刷新格子池、物品视图与放置反馈。</summary>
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
        private readonly HashSet<string> removed = new(StringComparer.Ordinal);
        private readonly Vector3[] extentCorners = new Vector3[4];

        internal bool HasPlacementPreview { get; private set; }
        internal bool HasGridLines => gridLines != null;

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
        internal void Render(ContainerUI owner, ContainerGridLayout layout, ContainerDisplaySnapshot snapshot,
            CellUI cellPrefab, ItemViewUI itemPrefab)
        {
            ApplyShape(owner, layout, snapshot.ValidCells, cellPrefab);
            DrawBorders(layout, snapshot.Grid);
            RefreshItems(owner, layout, snapshot.Items, itemPrefab);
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
        private void DrawBorders(ContainerGridLayout layout, LoadoutGrid grid)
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
                bool right = grid.ContainsCell(cell + Vector2Int.right);
                bool below = grid.ContainsCell(cell + nextRow);
                float rightEdge = p.x + layout.CellSize.x, bottomEdge = p.y - layout.CellSize.y;
                float endX = right ? next.x : rightEdge, endY = below ? next.y : bottomEdge;

                // 共享边由左格或上格画在间隙中心，缺邻格的边向内封口。
                if (!grid.ContainsCell(cell + Vector2Int.left))
                    borders.Add(new Rect(p.x, endY, outer, p.y - endY));
                if (!grid.ContainsCell(cell - nextRow))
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
            IReadOnlyList<ItemDisplaySnapshot> items, ItemViewUI itemPrefab)
        {
            removed.Clear();
            foreach (string id in itemViews.Keys) removed.Add(id);
            for (int i = 0; i < items.Count; i++) removed.Remove(items[i].Id);
            foreach (string id in removed)
            {
                if (itemViews[id] != null)
                {
                    itemViews[id].gameObject.SetActive(false);
                    UnityEngine.Object.Destroy(itemViews[id].gameObject);
                }
                itemViews.Remove(id);
            }
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (!itemViews.TryGetValue(item.Id, out ItemViewUI view) || view == null)
                {
                    view = UnityEngine.Object.Instantiate(itemPrefab, layout.ItemLayer);
                    itemViews[item.Id] = view;
                }
                Vector2 size = layout.GetItemPixelSize(item.Size);
                ContainerGridLayout.SetRect(view.RectTransform, layout.ToPixel(item.Origin), size);
                view.Bind(owner, item, size);
                if (!view.gameObject.activeSelf) view.gameObject.SetActive(true);
            }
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

    /// <summary>按容器当前接线和格子尺寸完成坐标换算、矩形定位和面板尺寸计算。</summary>
    internal readonly struct ContainerGridLayout
    {
        internal readonly RectTransform GridRoot;
        internal readonly RectTransform ItemLayer;
        internal readonly Vector2 CellSize;
        private readonly RectTransform bodyRoot;
        private readonly Vector2 spacing;

        /// <summary>读取本次布局操作使用的 Inspector 引用和尺寸。</summary>
        internal ContainerGridLayout(RectTransform gridRoot, RectTransform itemLayer, RectTransform bodyRoot,
            Vector2 cellSize, Vector2 spacing)
        {
            GridRoot = gridRoot;
            ItemLayer = itemLayer;
            this.bodyRoot = bodyRoot;
            CellSize = cellSize;
            this.spacing = spacing;
        }

        /// <summary>验证网格接线、手动布局模式和尺寸，拒绝无法按坐标定位的布局。</summary>
        internal bool Validate(out string error)
        {
            error = null;
            if (GridRoot == null || ItemLayer == null || ItemLayer == GridRoot)
                error = "请接线格子根节点和独立物品层。";
            else if (ItemLayer.parent != GridRoot)
                error = "物品层必须位于格子根节点下，共用左上原点。";
            else if (GridRoot.TryGetComponent(out LayoutGroup layout) && layout.enabled)
                error = "格子根节点不能启用自动布局；有效格须由显式坐标定位。";
            else if (!FinitePositive(CellSize.x) || !FinitePositive(CellSize.y)
                || !FinitePositive(CellSize.x + spacing.x) || !FinitePositive(CellSize.y + spacing.y))
                error = "格子尺寸和包含间距的步距必须为有限正数。";
            return error == null;
        }

        /// <summary>将屏幕点映射到左上原点的格坐标，格子间隙不参与命中。</summary>
        internal bool TryResolveCell(Vector2 screen, Camera camera, out Vector2Int coordinate)
        {
            coordinate = default;
            if (GridRoot == null
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(GridRoot, screen, camera, out Vector2 local)) return false;
            float x = local.x - GridRoot.rect.xMin, y = GridRoot.rect.yMax - local.y;
            if (!FiniteNonNegative(x) || !FiniteNonNegative(y)) return false;
            float pitchX = CellSize.x + spacing.x, pitchY = CellSize.y + spacing.y;
            if (x / pitchX >= int.MaxValue || y / pitchY >= int.MaxValue) return false;
            int column = Mathf.FloorToInt(x / pitchX), row = Mathf.FloorToInt(y / pitchY);
            if (x - column * pitchX >= CellSize.x || y - row * pitchY >= CellSize.y) return false;
            coordinate = new Vector2Int(column, row);
            return true;
        }

        /// <summary>计算覆盖指定列数和行数的像素尺寸，包含内部间距。</summary>
        internal Vector2 GetItemPixelSize(Vector2Int size) => new Vector2(
            size.x < 1 ? 0f : CellSize.x * size.x + spacing.x * (size.x - 1),
            size.y < 1 ? 0f : CellSize.y * size.y + spacing.y * (size.y - 1));

        /// <summary>将网格坐标转换为左上锚点下的像素偏移。</summary>
        internal Vector2 ToPixel(Vector2Int coordinate) => new Vector2(
            coordinate.x * (CellSize.x + spacing.x), -coordinate.y * (CellSize.y + spacing.y));

        /// <summary>将矩形统一定位到左上原点，并恢复标准缩放和朝向。</summary>
        internal static void SetRect(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            rect.localScale = Vector3.one;
            rect.localRotation = Quaternion.identity;
        }

        /// <summary>根据网格和容器槽的底边更新网格、主体和面板高度。</summary>
        internal void ApplyExtent(ContainerUI owner, Vector2 extent, Vector3[] extentCorners)
        {
            GridRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, extent.x);
            GridRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, extent.y);
            if (bodyRoot == null || bodyRoot.parent != owner.transform || !(owner.transform is RectTransform panel)
                || !GridRoot.IsChildOf(bodyRoot)) return;

            // 面板高度跟随内容；面板与 Body 的宽度仍由外部布局维护。
            float bodyHeight = Mathf.Max(0f, BottomExtent(GridRoot, extentCorners));
            RectTransform slotRect = owner.Slot != null ? owner.Slot.RectTransform : null;
            if (slotRect != null && slotRect.IsChildOf(bodyRoot)) bodyHeight = Mathf.Max(bodyHeight, BottomExtent(slotRect, extentCorners));
            bodyRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, bodyHeight);
            // 主体贴着标题下沿，底部留白与格子上沿一致。
            float bottomPadding = Mathf.Max(0f, -GridRoot.anchoredPosition.y);
            panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, -bodyRoot.anchoredPosition.y + bodyHeight + bottomPadding);
        }

        /// <summary>计算矩形最低角相对于主体顶部的距离。</summary>
        private float BottomExtent(RectTransform rect, Vector3[] extentCorners)
        {
            rect.GetWorldCorners(extentCorners);
            float extent = 0f;
            foreach (Vector3 corner in extentCorners)
                extent = Mathf.Max(extent, bodyRoot.rect.yMax - bodyRoot.InverseTransformPoint(corner).y);
            return extent;
        }

        /// <summary>判断数值是否为可用的非负距离。</summary>
        private static bool FiniteNonNegative(float value) => value >= 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        /// <summary>判断数值是否为有限正长度。</summary>
        private static bool FinitePositive(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
