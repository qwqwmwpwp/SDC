using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

// 确认框不创建列表行。选枪和预设列表按需扩充，最多保留一页。
internal sealed class GunsmithDialog : MonoBehaviour, IPointerClickHandler
{
    [SerializeField] private TMP_Text title, message, pageLabel;
    [SerializeField] private GunsmithButton rowTemplate;
    [SerializeField, Min(1)] private int pageSize = 6;
    [SerializeField, Min(0)] private float spacing = 8;
    [SerializeField] private GunsmithButton previous, next, accept, cancel;

    private readonly List<GunsmithButton> rows = new();
    private IReadOnlyList<string> entries;
    private Action<int> choose;
    private int page;
    internal bool Visible => gameObject.activeSelf;

    internal void Ask(string heading, string detail, string action, Action yes)
    {
        Show(heading, detail);
        accept.Label.text = action;
        accept.Click = () => { Hide(); yes(); };
        accept.gameObject.SetActive(true);
    }

    internal void List(string heading, IReadOnlyList<string> names, Action<int> select)
    {
        Show(heading, "");
        entries = names;
        choose = select;
        page = 0;
        Refresh();
    }

    private void Show(string heading, string detail)
    {
        Hide();
        title.text = heading;
        message.text = detail;
        previous.Click = () => { page--; Refresh(); };
        next.Click = () => { page++; Refresh(); };
        cancel.Click = Hide;
        gameObject.SetActive(true);
    }

    private void Refresh()
    {
        int first = page * pageSize;
        int visible = Mathf.Min(pageSize, entries.Count - first);
        var origin = (RectTransform)rowTemplate.transform;
        while (rows.Count < visible)
        {
            int index = rows.Count;
            var row = Instantiate(rowTemplate, origin.parent, false);
            ((RectTransform)row.transform).anchoredPosition = origin.anchoredPosition
                + Vector2.down * ((origin.rect.height + spacing) * index);
            row.Click = () =>
            {
                int key = page * pageSize + index;
                var callback = choose;
                Hide();
                callback(key);
            };
            rows.Add(row);
        }
        for (int i = 0; i < rows.Count; i++)
        {
            if (i < visible) rows[i].Label.text = entries[first + i];
            rows[i].gameObject.SetActive(i < visible);
        }
        int count = (entries.Count + pageSize - 1) / pageSize;
        previous.gameObject.SetActive(page > 0);
        next.gameObject.SetActive(page + 1 < count);
        pageLabel.text = count > 1 ? $"{page + 1} / {count}" : "";
    }

    internal void Hide()
    {
        gameObject.SetActive(false);
        entries = null;
        choose = null;
        accept.Click = null;
        accept.gameObject.SetActive(false);
        previous.gameObject.SetActive(false);
        next.gameObject.SetActive(false);
        pageLabel.text = "";
        foreach (var row in rows) row.gameObject.SetActive(false);
    }

    public void OnPointerClick(PointerEventData e)
    {
        if (e.pointerCurrentRaycast.gameObject == gameObject) Hide();
    }
}
