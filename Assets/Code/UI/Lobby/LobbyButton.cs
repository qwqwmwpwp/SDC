using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static LobbyCanvas;

// 图片热区只接收指针事件；文字按钮可以原位换标题和主次状态，不重建控件。
internal sealed class LobbyButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    internal Action Click, Hover;
    private TMP_Text caption;
    private Image background;
    private bool primary, hovered;

    internal void Bind(Image image, TMP_Text label, bool highlighted)
    {
        background = image;
        caption = label;
        SetPrimary(highlighted);
    }

    internal void SetText(string value)
    {
        if (caption.text == value) return;
        name = caption.text = value;
    }

    internal void SetPrimary(bool value)
    {
        primary = value;
        background.color = hovered ? White : primary ? Gold : new Color32(34, 54, 79, 245);
        caption.color = hovered || primary ? Ink : White;
    }

    private void Highlight(bool value)
    {
        if (!caption || hovered == value) return;
        hovered = value;
        SetPrimary(primary);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        Highlight(true);
        Hover?.Invoke();
    }

    public void OnPointerExit(PointerEventData eventData) => Highlight(false);
    private void OnDisable() => Highlight(false);
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && isActiveAndEnabled) Click?.Invoke();
    }
}
