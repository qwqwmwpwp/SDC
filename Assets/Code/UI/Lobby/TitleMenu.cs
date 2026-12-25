using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

internal sealed class TitleMenu : MonoBehaviour
{
    [Serializable]
    private struct Entry
    {
        public LobbyButton area;
        public Image label;
        public Sprite highlighted;
    }

    [SerializeField] private RectTransform actors, foreground;
    [SerializeField] private GameObject submenu;
    [SerializeField] private LobbyButton enter, escape;
    [Tooltip("依次为开始、联机、设置、退出、创建和加入。")]
    [SerializeField] private Entry[] entries;
    private RectTransform canvas;
    private Vector2[] offsets;
    private Vector2 actorsOrigin, foregroundOrigin, parallax;
    private int selected;
    private bool expanded;
    private Action<int> command;

    internal void Init(RectTransform canvas, Action<int> command)
    {
        this.canvas = canvas;
        this.command = command;
        // 只在初始化时记录设计位置，防止重新打开时把动画偏移叠加到基准上。
        actorsOrigin = actors.anchoredPosition;
        foregroundOrigin = foreground.anchoredPosition;
        offsets = new Vector2[entries.Length];
        for (int n = 0; n < entries.Length; n++)
        {
            int i = n;
            entries[i].area.Click = () => Select(i);
            entries[i].area.Hover = () => Focus(i);
            offsets[i] = entries[i].label.rectTransform.anchoredPosition;
        }
        enter.Click = () => Select(selected);
        escape.Click = Back;
    }

    internal void Show()
    {
        parallax = Vector2.zero;
        for (int i = 0; i < entries.Length; i++)
            entries[i].label.rectTransform.anchoredPosition = offsets[i];
        Focus(0);
        PositionArt();
    }

    private void Focus(int index)
    {
        if (index < 4 && index != 1) expanded = false;
        selected = index;
        submenu.SetActive(expanded);
        for (int i = 0; i < entries.Length; ++i)
            entries[i].label.overrideSprite = Selected(i) ? entries[i].highlighted : null;
    }

    private bool Selected(int id) => selected == id || expanded && id == 1;

    private void Select(int index)
    {
        if (index != 1) { command(index); return; }
        expanded = true;
        Focus(4);
    }

    private void Back()
    {
        if (!expanded) { command(3); return; }
        expanded = false;
        Focus(1);
    }

    internal void Tick()
    {
        float blend = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 18f);
        for (int i = 0; i < entries.Length; ++i)
        {
            var rect = entries[i].label.rectTransform;
            rect.anchoredPosition = Vector2.Lerp(rect.anchoredPosition, offsets[i] +
                (Selected(i) ? Vector2.right * 5f : Vector2.zero), blend);
        }
        if (Mouse.current != null)
        {
            Vector2 mouse = Mouse.current.position.ReadValue();
            var target = new Vector2(Mathf.Clamp(mouse.x / Screen.width - .5f, -.5f, .5f),
                Mathf.Clamp(mouse.y / Screen.height, 0f, 1f));
            parallax = Vector2.Lerp(parallax, target, blend * .4f);
        }
        PositionArt();
        var k = Keyboard.current;
        if (k == null) return;
        if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) Select(selected);
        else if (k.escapeKey.wasPressedThisFrame || expanded && k.leftArrowKey.wasPressedThisFrame) Back();
        else if (selected == 1 && k.rightArrowKey.wasPressedThisFrame) Select(1);
        else if (k.upArrowKey.wasPressedThisFrame || k.downArrowKey.wasPressedThisFrame)
        {
            int step = k.upArrowKey.wasPressedThisFrame ? -1 : 1;
            Focus(selected >= 4 ? 4 + (selected + step) % 2 : (selected + 4 + step) % 4);
        }
    }

    private void PositionArt()
    {
        // 窄屏时站台向上下扩展，人物也随站台落地，避免露出立绘下沿。
        float extension = Mathf.Max(0f, (canvas.rect.height - ((RectTransform)transform).rect.height) * .5f);
        actors.anchoredPosition = actorsOrigin + Vector2.down * extension + Vector2.Scale(parallax, new Vector2(-5, -3));
        foreground.anchoredPosition = foregroundOrigin + Vector2.down * extension + Vector2.Scale(parallax, new Vector2(15, -6));
    }
}
