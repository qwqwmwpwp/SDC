using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// 所有位置沿用美术稿的左上角坐标。交互区始终完整可见，只有站台空景随宽高比裁切。
internal sealed class LobbyCanvas
{
    internal static readonly Color Ink = new Color32(11, 23, 40, 247);
    internal static readonly Color Gold = new Color32(255, 157, 33, 255);
    internal static readonly Color White = new Color32(247, 245, 239, 255);
    internal static readonly Color Muted = new Color32(169, 187, 210, 255);
    internal static readonly Color Line = new Color32(156, 180, 207, 75);
    internal readonly LobbyAssets Art;
    internal readonly RectTransform Root;
    internal RectTransform Page { get; private set; }
    private readonly Canvas canvas;
    private readonly Image scene;
    private readonly EventSystem ownEvents;
    private readonly TMP_Text message;
    private double messageUntil;

    internal LobbyCanvas(LobbyAssets art, Transform parent)
    {
        Art = art;
        if (!EventSystem.current) ownEvents = Object.Instantiate(art.input, parent);
        var go = new GameObject("车站大厅", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(parent, false);
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scene = Picture((RectTransform)go.transform, "站台", null, 0, 0, 1920, 1080);
        var fitter = scene.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = 16f / 9f;
        Root = Rect(go.transform, "画面", 0, 0, 1920, 1080);
        Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.one * .5f;
        Root.anchoredPosition = Vector2.zero;
        var toast = Fill(Root, "消息", 460, 886, 1000, 68, Ink);
        message = Label(toast.rectTransform, "", 12, 0, 976, 68, 26, Gold, TextAlignmentOptions.Center);
        toast.gameObject.SetActive(false);
    }

    internal void Open(Sprite background)
    {
        ClosePage();
        canvas.gameObject.SetActive(true);
        scene.sprite = background;
        scene.color = background ? Color.white : new Color(0.02f, .05f, .10f, .8f);
        Page = Rect(Root, "页面", 0, 0, 1920, 1080);
        Page.SetAsFirstSibling();
    }

    internal void Notify(string text)
    {
        message.text = text;
        message.transform.parent.gameObject.SetActive(true);
        messageUntil = Time.realtimeSinceStartupAsDouble + 4;
    }

    internal void Tick()
    {
        if (message.transform.parent.gameObject.activeSelf && Time.realtimeSinceStartupAsDouble >= messageUntil)
            message.transform.parent.gameObject.SetActive(false);
    }

    // 当帧撤销点击和文本焦点，进场时也释放整备页、列表与事件回调。
    private void ClosePage()
    {
        if (!Page) return;
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
        message.transform.parent.gameObject.SetActive(false);
        Page.gameObject.SetActive(false);
        Object.Destroy(Page.gameObject);
        Page = null;
    }

    internal void Hide()
    {
        ClosePage();
        canvas.gameObject.SetActive(false);
    }

    internal void Destroy()
    {
        if (ownEvents) Object.Destroy(ownEvents.gameObject);
        if (canvas) Object.Destroy(canvas.gameObject);
    }

    internal static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
    {
        var t = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        t.SetParent(parent, false);
        t.anchorMin = t.anchorMax = t.pivot = Vector2.up;
        t.anchoredPosition = new Vector2(x, -y);
        t.sizeDelta = new Vector2(w, h);
        return t;
    }

    internal static Image Picture(Transform parent, string name, Sprite sprite, float x, float y, float w, float h)
    {
        var image = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.sprite = sprite;
        return image;
    }

    internal static Image Fill(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var image = Picture(parent, name, null, x, y, w, h);
        image.color = color;
        return image;
    }

    // 大厅和房间共用设计稿的行底图。列坐标相对行左侧，最后一个值为末列右边界。
    internal sealed class Row
    {
        private readonly LobbyAssets art;
        internal readonly Image Bar;
        internal readonly TMP_Text[] Cells;
        internal LobbyButton Action;

        internal Row(LobbyCanvas ui, string name, int y, int fontSize, params int[] columns)
        {
            art = ui.Art;
            Bar = Picture(ui.Page, name, art.row, 225, y, 1472, 56);
            Cells = new TMP_Text[columns.Length - 1];
            for (int i = 0; i < Cells.Length; ++i)
                Cells[i] = ui.Label(Bar.transform, "", columns[i], 0, columns[i + 1] - columns[i] - 12, 56, fontSize);
        }

        internal void Select(bool selected)
        {
            Bar.sprite = selected ? art.selectedRow : art.row;
            Cells[0].color = selected ? Gold : White;
        }
    }

    internal TMP_Text Label(Transform parent, string text, float x, float y, float w, float h, float size,
        Color? color = null, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        var label = Rect(parent, "文字", x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
        label.raycastTarget = false;
        label.font = Art.font;
        label.fontSize = size;
        label.fontStyle = FontStyles.Italic;
        label.richText = false;
        label.text = text;
        label.color = color ?? White;
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Ellipsis;
        label.alignment = alignment;
        return label;
    }

    internal static LobbyButton Hit(Image area, Action click, Action hover = null)
    {
        area.raycastTarget = true;
        var hit = area.gameObject.AddComponent<LobbyButton>();
        hit.Click = click;
        hit.Hover = hover;
        return hit;
    }

    internal LobbyButton Button(Transform parent, string text, float x, float y, float width, Action action,
        bool primary = false, float height = 55, float fontSize = 26)
    {
        var bg = Picture(parent, text, null, x, y, width, height);
        var hit = Hit(bg, action);
        hit.Bind(bg, Label(bg.transform, text, 6, 0, width - 12, height, fontSize,
            alignment: TextAlignmentOptions.Center), primary);
        return hit;
    }

    internal TMP_InputField Field(string name, string text, float x, float y, float width, int limit, bool number = false)
    {
        var back = Fill(Page, name, x, y, width, 56, new Color32(25, 43, 65, 255));
        back.raycastTarget = true;
        Fill(back.transform, "下划线", 0, 54, width, 2, Muted);
        var view = Rect(back.transform, "输入区", 15, 0, width - 30, 54);
        view.gameObject.AddComponent<RectMask2D>();
        var label = Label(view, "", 0, 0, width - 30, 54, 26);
        label.fontStyle = FontStyles.Normal;
        label.overflowMode = TextOverflowModes.Overflow;
        var field = back.gameObject.AddComponent<TMP_InputField>();
        field.targetGraphic = back;
        field.textViewport = view;
        field.textComponent = label;
        field.characterLimit = limit;
        field.richText = false;
        field.caretColor = Gold;
        field.customCaretColor = true;
        if (number) field.contentType = TMP_InputField.ContentType.IntegerNumber;
        field.text = text;
        return field;
    }

    internal void Heading(string title, string english)
    {
        Picture(Page, "顶线", Art.top, 0, 28, 1920, 20);
        Picture(Page, "SDC", Art.mark, 1534, 58, 164, 38);
        Label(Page, title, 240, 30, 340, 94, 52).fontStyle |= FontStyles.Bold;
        var sub = Label(Page, english, 558, 55, 825, 51, 25, Muted);
        sub.characterSpacing = 14;
        Picture(Page, "底板", Art.footer, 0, 1000, 1920, 80);
        Picture(Page, "底线", Art.bottom, 0, 996, 1920, 16);
    }

    internal TMP_Text Prompt(string confirm, Action action, Action back)
    {
        Picture(Page, "Enter", Art.enter, 238, 1013, 72, 37);
        var label = Label(Page, confirm, 328, 1006, 224, 50, 27);
        Hit(Fill(Page, confirm, 224, 1004, 314, 61, Color.clear), action);
        Picture(Page, "Esc", Art.esc, 570, 1012, 60, 38);
        Label(Page, "返回", 647, 1006, 150, 50, 27);
        Hit(Fill(Page, "返回", 563, 1004, 210, 61, Color.clear), back);
        return label;
    }
}
