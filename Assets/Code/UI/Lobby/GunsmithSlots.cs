using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static RPG4.Backpack.Items.ItemAssemblySlots;

// 拆装只经会话。卡片持有父物品和局部槽名，不能用同名槽跨父件复用选择。
[Serializable]
internal sealed class GunsmithSlots
{
    [Serializable]
    private struct Style
    {
        public string slot;
        public Sprite symbol, anchor;
        public Color lineColor;
        public Vector2 offset;
    }

    [SerializeField] private Style[] styles;
    [SerializeField] private Sprite fallback, pinEmpty, pinSelected, pinMissing, checkOn, checkOff;
    [SerializeField] private Image lineTemplate, pinTemplate;
    [SerializeField] private GunsmithCard template;
    [SerializeField] private RectTransform handle;
    [SerializeField] private RectTransform bounds, popup, hintRoot;
    [SerializeField] private TMP_Text hint, paging;
    [SerializeField] private GunsmithButton prev, next, filterInstalled, filterEmpty, filterOwned;
    [SerializeField] private Image installedCheck, emptyCheck, ownedCheck;
    [SerializeField] private Vector2 gap = new(32, 48);

    private sealed class Slot
    {
        internal GunsmithCard Card;
        internal Image Line, Pin;
        internal ItemId Parent, Child;
        internal string Id;
        internal Style Style;
        internal bool Missing;
    }

    private readonly List<Slot> slots = new();
    private readonly List<GunsmithCard> options = new();
    private readonly List<GunsmithChoice> choices = new();
    private readonly List<Rect> occupied = new();
    private GunsmithSession session;
    private Slot open;
    private int page, capacity, count;
    private bool installed = true, empty = true, owned, popupPlaced;
    private Action<InventoryEntry> show;
    private Action changed;
    private Action<string> notice;
    internal bool HasPopup => open != null;
    internal bool LayoutDirty { get; private set; }

    internal void SetVisible(bool visible)
    {
        // 对比时保留草稿和展开位置，隐藏不属于原枪的标记。
        template.transform.parent.gameObject.SetActive(visible);
        lineTemplate.transform.parent.gameObject.SetActive(visible);
        if (open != null) popup.gameObject.SetActive(visible);
        hintRoot.gameObject.SetActive(false);
        LayoutDirty = true;
    }

    internal void Bind(GunsmithSession value, Action<InventoryEntry> preview, Action refresh, Action<string> notify)
    {
        session = value;
        show = preview;
        changed = refresh;
        notice = notify;
        filterInstalled.Click = () => { installed = !installed; Redraw(); };
        filterEmpty.Click = () => { empty = !empty; Redraw(); };
        filterOwned.Click = () =>
        {
            owned = !owned;
            ownedCheck.sprite = owned ? checkOn : checkOff;
            var previous = open;
            if (previous == null) return;
            ClosePopup();
            Open(previous);
        };
        prev.Click = () => { page--; PaintOptions(); };
        next.Click = () => { page++; PaintOptions(); };
    }

    internal void Redraw()
    {
        ClosePopup();
        ownedCheck.sprite = owned ? checkOn : checkOff;
        installedCheck.sprite = installed ? checkOn : checkOff;
        emptyCheck.sprite = empty ? checkOn : checkOff;
        count = 0;
        foreach (var parent in ItemAssemblyTraversal.Enumerate(session.Draft.RuntimeItem))
        {
            if (parent.Assembly.Slots.Count == 0) continue;
            var prior = session.Original.RuntimeItem;
            if (parent.ItemId != prior.ItemId)
                ItemAssemblyTraversal.TryFind(session.Original.RuntimeItem, parent.ItemId, out prior);
            foreach (var slot in parent.Assembly.Slots)
            {
                var child = parent.Assembly.GetChild(slot.SlotId);
                if (child == null ? !empty : !installed) continue;
                var entry = Acquire(count++);
                entry.Parent = parent.ItemId;
                entry.Id = slot.SlotId;
                entry.Child = child?.ItemId ?? ItemId.None;
                entry.Missing = session.IsMissing(entry.Child);
                entry.Style = GetStyle(slot.SlotId);
                bool unchanged = prior?.Assembly.GetChild(slot.SlotId)?.ItemId == entry.Child;
                string title = slot.SlotId switch { Rail => "镜座", Optic => "瞄具", _ => slot.DisplayName };
                entry.Card.Bind(child == null ? null : session.Display(child), entry.Style.symbol, title, unchanged, entry.Missing);
                entry.Card.gameObject.SetActive(true);
            }
        }
        for (int i = count; i < slots.Count; ++i)
        {
            slots[i].Card.gameObject.SetActive(false);
            slots[i].Pin.gameObject.SetActive(false);
            slots[i].Line.gameObject.SetActive(false);
        }
        LayoutDirty = true;
    }

    private Style GetStyle(string slot)
    {
        foreach (var style in styles)
            if (style.slot == slot) return style;
        return new Style { symbol = fallback, anchor = pinEmpty, lineColor = Color.white, offset = new Vector2(0, 200) };
    }

    private Slot Acquire(int index)
    {
        if (index < slots.Count) return slots[index];
        var entry = new Slot
        {
            Card = UnityEngine.Object.Instantiate(template, template.transform.parent, false),
            Pin = UnityEngine.Object.Instantiate(pinTemplate, pinTemplate.transform.parent, false),
            Line = UnityEngine.Object.Instantiate(lineTemplate, lineTemplate.transform.parent, false)
        };
        entry.Card.Button.Click = () =>
        {
            var prior = open;
            ClosePopup();
            if (prior != entry) Open(entry);
        };
        slots.Add(entry);
        return entry;
    }

    private void Open(Slot slot)
    {
        choices.Clear();
        if (slot.Child.IsValid) choices.Add(null);
        foreach (var choice in session.Choices(slot.Parent, slot.Id))
            if (!owned || choice.Owned) choices.Add(choice);
        if (choices.Count == 0)
        {
            notice(owned ? "没有可用配件，可关闭「仅看已有配件」试装。" : "此处没有兼容配件。");
            return;
        }
        open = slot;
        slot.Card.Select(true);
        handle.SetParent(slot.Card.Rect, false);
        handle.gameObject.SetActive(true);
        page = 0;
        capacity = Mathf.Max(1, Mathf.FloorToInt((popup.rect.width - 12) / (template.Rect.rect.width + 6)));
        popup.gameObject.SetActive(true);
        LayoutDirty = true;
        PaintOptions();
    }

    private void PaintOptions()
    {
        show(session.Draft);
        hintRoot.gameObject.SetActive(false);
        // 分页按可容纳数量计算，已创建的卡片数只由实际展示过的候选决定。
        int pages = (choices.Count + capacity - 1) / capacity;
        int first = page * capacity;
        int visible = Mathf.Min(capacity, choices.Count - first);
        while (options.Count < visible)
        {
            int index = options.Count;
            var card = UnityEngine.Object.Instantiate(template, popup, false);
            card.Button.Hover = active => Hover(choices[page * capacity + index], active);
            card.Button.Click = () => Choose(choices[page * capacity + index]);
            options.Add(card);
        }
        prev.gameObject.SetActive(page > 0);
        next.gameObject.SetActive(page + 1 < pages);
        paging.text = pages > 1 ? $"{page + 1} / {pages}" : "选择配件";
        for (int i = 0; i < options.Count; ++i)
        {
            var card = options[i];
            card.gameObject.SetActive(i < visible);
            if (i >= visible) continue;
            var choice = choices[first + i];
            card.Rect.anchoredPosition = new Vector2((i - (visible - 1) * .5f) * (template.Rect.rect.width + 6), 14);
            bool current = choice?.Item.RuntimeItem.ItemId == open.Child;
            card.Bind(choice?.Item, open.Style.symbol, null, current, choice?.Owned == false);
            card.Select(current);
        }
    }

    private void Choose(GunsmithChoice choice)
    {
        if (open == null) return;
        if (choice?.Item.RuntimeItem.ItemId == open.Child) { ClosePopup(); return; }
        if (!session.TrySet(open.Parent, open.Id, choice, out var error)) { notice(error); return; }
        changed();
    }

    private void Hover(GunsmithChoice choice, bool active)
    {
        if (open == null) return;
        hintRoot.gameObject.SetActive(active);
        if (!active)
        {
            show(session.Draft);
            return;
        }
        bool current = choice?.Item.RuntimeItem.ItemId == open.Child;
        if (!current && !session.TrySet(open.Parent, open.Id, choice, out var error, preview: true))
        {
            hint.text = error;
            show(session.Draft);
            return;
        }
        var item = choice?.Item;
        if (item == null)
            hint.text = open.Id == Rail ? "卸下镜座，已装瞄具随镜座一同退回。" : "卸下当前部件";
        else
        {
            var mag = item.RuntimeItem.MagazineState;
            string detail = mag != null ? $"余弹 {mag.RoundCount} / {mag.Capacity}" : $"占格 {item.Size.x} × {item.Size.y}";
            if (item.RuntimeItem.GetFragment<TextFragment>() is { } text && mag == null) detail = text.Text;
            hint.text = $"{item.Definition.DisplayName}　{choice.Source}\n{detail}";
        }
        show(current ? session.Draft : session.Hover);
    }

    internal void ClosePopup()
    {
        if (open == null) return;
        open.Card.Select(false);
        handle.gameObject.SetActive(false);
        open = null;
        popupPlaced = false;
        hintRoot.gameObject.SetActive(false);
        popup.gameObject.SetActive(false);
        show(session.Draft);
        LayoutDirty = true;
    }

    // 所有点与卡片共用枪械画面的中心坐标。缩放超出屏幕时仍允许选择该槽。
    internal void Project(GunsmithStage stage, Rect viewport)
    {
        LayoutDirty = false;
        occupied.Clear();
        for (int i = 0; i < count; i++)
        {
            var slot = slots[i];
            bool found = stage.TryProject(slot.Parent, slot.Id, out var uv);
            var point = found ? viewport.min + Vector2.Scale(uv, viewport.size) : Vector2.zero;
            var card = slot.Card.Rect;
            // 展开后固定按钮位置。悬停替换父件也不能把候选移出光标。
            if (open == null || !popupPlaced)
                card.anchoredPosition = FindSpace(point + slot.Style.offset, card.rect.size);
            var delta = card.anchoredPosition - point;
            bool visible = found && viewport.Contains(point);
            slot.Pin.gameObject.SetActive(visible);
            slot.Line.gameObject.SetActive(visible);
            if (!visible) continue;
            slot.Pin.sprite = slot.Missing ? pinMissing : slot == open ? pinSelected :
                slot.Child.IsValid ? slot.Style.anchor : pinEmpty;
            slot.Pin.rectTransform.anchoredPosition = point;
            slot.Line.color = slot.Style.lineColor;
            var line = slot.Line.rectTransform;
            line.anchoredPosition = point;
            line.sizeDelta = new Vector2(delta.magnitude, line.sizeDelta.y);
            line.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        }
        if (open != null && !popupPlaced)
        {
            var at = open.Card.Rect.anchoredPosition;
            float dir = at.y < 0 ? 1 : -1;
            var limit = viewport.size * .5f - popup.rect.size * .5f - new Vector2(24, 80);
            popup.anchoredPosition = new Vector2(Mathf.Clamp(at.x, -limit.x, limit.x),
                Mathf.Clamp(at.y + dir * ((open.Card.Rect.rect.height + popup.rect.height) * .5f + (dir > 0 ? 30 : 6)),
                    -limit.y, limit.y));
            hintRoot.anchoredPosition = popup.anchoredPosition + Vector2.up * dir *
                ((popup.rect.height + hintRoot.rect.height) * .5f + 6);
        }
        popupPlaced = open != null;
    }

    private Vector2 FindSpace(Vector2 position, Vector2 size)
    {
        var area = bounds.rect;
        area.position += bounds.anchoredPosition;
        var step = size + gap;
        var min = area.min + step * .5f;
        var max = area.max - step * .5f;
        Vector2 start = Vector2.Min(max, Vector2.Max(min, position));
        // 贴边后的首选位置已经最近，旋转时只有卡片相撞才需要搜索周围格子。
        var preferred = new Rect(start - step * .5f, step);
        if (Free(preferred))
        {
            occupied.Add(preferred);
            return start;
        }
        Vector2 best = start;
        float score = float.MaxValue;
        for (int y = -3; y <= 3; ++y)
        for (int x = -6; x <= 6; ++x)
        {
            var p = start + Vector2.Scale(step, new Vector2(x, y));
            if (p.x < min.x || p.y < min.y || p.x > max.x || p.y > max.y) continue;
            float distance = (position - p).sqrMagnitude;
            if (distance >= score) continue;
            if (!Free(new Rect(p - step * .5f, step))) continue;
            best = p;
            score = distance;
        }
        occupied.Add(new Rect(best - step * .5f, step));
        return best;

        bool Free(Rect candidate)
        {
            foreach (var other in occupied)
                if (candidate.Overlaps(other)) return false;
            return true;
        }
    }
}
