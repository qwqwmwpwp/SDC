using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static LobbyCanvas;

internal sealed class TitleMenu
{
    private readonly LobbyCanvas ui;
    private readonly Action<int> command;
    private readonly Image[] labels = new Image[6];
    private readonly Vector2[] offsets = new Vector2[6];
    private RectTransform actors, foreground, submenu;
    private int selected;
    private bool expanded;
    private Vector2 parallax;

    internal TitleMenu(LobbyCanvas ui, Action<int> command)
    {
        this.ui = ui;
        this.command = command;
        var root = ui.Page;
        var art = ui.Art;
        actors = Rect(root, "远景", 0, 0, 1920, 1080);
        Layer(actors, art.repairShadow, 1190, 2017);
        Layer(actors, art.patrolShadow, 3084, 1914);
        Layer(actors, art.repair, 1181, 793);
        Layer(actors, art.patrol, 2964, 601);
        foreground = Layer(root, art.conductor, 1913, 41).rectTransform;
        PositionArt();
        Layer(root, art.logo, 371, 487);
        submenu = Rect(root, "联机选项", 0, 0, 1920, 1080);
        Layer(submenu, art.submenu, 730, 1195);
        int[] x = { 386, 383, 389, 380, 768, 757 };
        int[] y = { 1084, 1212, 1343, 1464, 1212, 1333 };
        for (int n = 0; n < 6; ++n)
        {
            int i = n;
            var parent = i < 4 ? root : submenu;
            var hit = Fill(parent, art.normal[i].name, i < 4 ? 180 : 369, y[i] * .5f - 9,
                i < 4 ? 184 : 203, 61, Color.clear);
            Hit(hit, () => Select(i), () => Focus(i));
            labels[i] = Layer(parent, art.normal[i], x[i], y[i]);
            offsets[i] = labels[i].rectTransform.anchoredPosition;
        }
        var enter = Layer(root, art.confirm, 381, 1935);
        var esc = Layer(root, art.back, 696, 1935);
        Hit(enter, () => Select(selected));
        Hit(esc, Back);
        Focus(0);
    }

    private static Image Layer(Transform parent, Sprite sprite, float x, float y) =>
        Picture(parent, sprite.name, sprite, x / 2f, y / 2f, sprite.rect.width / 2f, sprite.rect.height / 2f);

    private void Focus(int index)
    {
        if (index < 4 && index != 1) expanded = false;
        selected = index;
        submenu.gameObject.SetActive(expanded);
        for (int i = 0; i < labels.Length; ++i)
            labels[i].sprite = Selected(i) ? ui.Art.active[i] : ui.Art.normal[i];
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
        for (int i = 0; i < labels.Length; ++i)
        {
            var rect = labels[i].rectTransform;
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
        float extension = Mathf.Max(0f, (((RectTransform)ui.Root.parent).rect.height - 1080f) * .5f);
        actors.anchoredPosition = new Vector2(0, -extension) + Vector2.Scale(parallax, new Vector2(-5, -3));
        foreground.anchoredPosition = new Vector2(956.5f, -20.5f - extension) + Vector2.Scale(parallax, new Vector2(15, -6));
    }
}
