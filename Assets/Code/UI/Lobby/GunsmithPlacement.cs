using System;
using RPG4.LoadoutTemplate;
using TMPro;
using UnityEngine;

// 仅当改装后的枪放不回原格时展开。在同一容器内选择左上格，不搬动周围物品。
internal sealed class GunsmithPlacement : MonoBehaviour
{
    [SerializeField] private TMP_Text title, details;
    [SerializeField] private GunsmithGrid grid;
    [SerializeField] private GunsmithButton ok, cancel;
    internal bool Visible => gameObject.activeSelf;

    internal void Open(GunsmithSession session, Action<Vector2Int> apply)
    {
        var size = session.Draft.Size;
        var source = session.Location;
        title.text = $"{session.Source}　选择 {size.x} × {size.y} 空位";
        grid.Bind(source.ValidCells);
        foreach (var item in source.Items)
        {
            if (item.Id == session.Original.Id || session.WillConsume(item)) continue;
            grid.Occupy(new RectInt(item.Origin, item.Size));
        }

        Vector2Int origin = session.SuggestedOrigin ?? session.Original.Origin;
        grid.SelectCell = Select;
        cancel.Click = Hide;
        ok.Click = () => { Hide(); apply(origin); };
        Select(origin);
        gameObject.SetActive(true);

        void Select(Vector2Int point)
        {
            origin = point;
            bool allowed = session.TryApply(out string error, preview: true, relocate: true, preferredOrigin: point);
            details.text = allowed ? $"第 {point.y + 1} 行，第 {point.x + 1} 列　·　点击格子另选\n{session.ReturnSummary}" : error;
            ok.gameObject.SetActive(allowed);
            grid.Preview(new RectInt(point, size), allowed);
        }
    }

    internal void Hide()
    {
        grid.SelectCell = null;
        ok.Click = null;
        gameObject.SetActive(false);
    }
}
