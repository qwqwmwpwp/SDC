using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 一个图形绘制整个换位区。只把有效格的点击交给上层，放置是否合法仍由整备事务判定。
[RequireComponent(typeof(CanvasRenderer))]
internal sealed class GunsmithGrid : MaskableGraphic, IPointerEnterHandler, IPointerMoveHandler,
    IPointerExitHandler, IPointerClickHandler
{
    [SerializeField, Min(0)] private float spacing = 2;
    [SerializeField] private Color free, taken, valid, invalid;
    private readonly HashSet<Vector2Int> cells = new();
    private readonly HashSet<Vector2Int> occupied = new();
    private Vector2Int dimensions;
    private Vector2Int? hovered;
    private RectInt footprint;
    private bool allowed;
    internal Action<Vector2Int> SelectCell;

    internal void Bind(IReadOnlyList<Vector2Int> shape)
    {
        cells.Clear();
        occupied.Clear();
        hovered = null;
        dimensions = Vector2Int.one;
        foreach (var cell in shape)
        {
            cells.Add(cell);
            dimensions = Vector2Int.Max(dimensions, cell + Vector2Int.one);
        }
    }

    internal void Occupy(RectInt item)
    {
        foreach (var cell in item.allPositionsWithin) occupied.Add(cell);
    }

    internal void Preview(RectInt area, bool canPlace)
    {
        footprint = area;
        allowed = canPlace;
        SetVerticesDirty();
    }

    // 绘制和命中共用左上角原点及格距，保留不规则容器的空洞和格间距。
    private float Layout(out Vector2 topLeft)
    {
        var bounds = rectTransform.rect;
        float step = Mathf.Min(bounds.width / dimensions.x, bounds.height / dimensions.y);
        topLeft = bounds.center + new Vector2(-dimensions.x, dimensions.y) * (step * .5f);
        return step;
    }

    private Rect CellRect(Vector2Int cell, Vector2 topLeft, float step)
    {
        var center = topLeft + new Vector2(cell.x + .5f, -cell.y - .5f) * step;
        var size = Vector2.one * (step - spacing);
        return new Rect(center - size * .5f, size);
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        if (cells.Count == 0) return;
        float step = Layout(out var topLeft);
        if (step <= spacing) return;
        foreach (var cell in cells)
        {
            var box = CellRect(cell, topLeft, step);
            var tint = footprint.Contains(cell) ? allowed ? valid : invalid
                : occupied.Contains(cell) ? taken : free;
            if (hovered == cell) tint = Color.Lerp(tint, Color.white, .26f);
            int index = vh.currentVertCount;
            vh.AddVert(box.min, tint, Vector2.zero);
            vh.AddVert(new Vector2(box.xMin, box.yMax), tint, Vector2.zero);
            vh.AddVert(box.max, tint, Vector2.zero);
            vh.AddVert(new Vector2(box.xMax, box.yMin), tint, Vector2.zero);
            vh.AddTriangle(index, index + 1, index + 2);
            vh.AddTriangle(index, index + 2, index + 3);
        }
    }

    private Vector2Int? Hit(Vector2 screen, Camera camera)
    {
        if (cells.Count == 0 || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rectTransform, screen, camera, out var local)) return null;
        float step = Layout(out var topLeft);
        if (step <= spacing) return null;
        var delta = local - topLeft;
        var cell = Vector2Int.FloorToInt(new Vector2(delta.x, -delta.y) / step);
        return cells.Contains(cell) && CellRect(cell, topLeft, step).Contains(local) ? cell : null;
    }

    public void OnPointerClick(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left || e.dragging) return;
        var cell = Hit(e.position, e.pressEventCamera);
        if (cell.HasValue && cell == Hit(e.pressPosition, e.pressEventCamera))
            SelectCell?.Invoke(cell.Value);
    }

    public void OnPointerEnter(PointerEventData e) => OnPointerMove(e);
    public void OnPointerMove(PointerEventData e) => Hover(Hit(e.position, e.enterEventCamera));
    public void OnPointerExit(PointerEventData e) => Hover(null);

    private void Hover(Vector2Int? cell)
    {
        if (hovered == cell) return;
        hovered = cell;
        SetVerticesDirty();
    }
}
