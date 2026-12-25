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
    [SerializeField] private TMP_Text caption;
    [SerializeField] private Image background;
    private Color idleBackground, idleCaption;
    private bool hovered;

    internal void SetText(string value)
    {
        if (caption.text == value) return;
        caption.text = value;
    }

    internal void SetPrimary(bool value)
    {
        idleBackground = value ? Gold : new Color32(34, 54, 79, 245);
        idleCaption = value ? Ink : White;
        if (!hovered) Apply(idleBackground, idleCaption);
    }

    private void Apply(Color fill, Color text)
    {
        background.color = fill;
        caption.color = text;
    }

    private void Highlight(bool value)
    {
        if (!caption || hovered == value) return;
        hovered = value;
        if (value)
        {
            // 静态按钮恢复预制体配色。悬停期间房间状态改变时，SetPrimary 会更新恢复值。
            idleBackground = background.color;
            idleCaption = caption.color;
            Apply(White, Ink);
        }
        else Apply(idleBackground, idleCaption);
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
