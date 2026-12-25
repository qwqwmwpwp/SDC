using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 只接收指针操作。Enter / Esc 交给整备页统一处理，避免 EventSystem 再次提交当前按钮。
internal sealed class GunsmithButton : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private Graphic highlight;
    [SerializeField] private TMP_Text label;
    internal Action Click;
    internal Action<bool> Hover;
    internal TMP_Text Label => label;

    public void OnPointerClick(PointerEventData e)
    {
        if (isActiveAndEnabled && e.button == PointerEventData.InputButton.Left) Click?.Invoke();
    }

    public void OnPointerEnter(PointerEventData e)
    {
        if (!isActiveAndEnabled) return;
        // 窗口内共用一个四边拉伸、无射线的悬停框。透明热区也能高亮，不改选中框和底色。
        if (highlight)
        {
            if (highlight.transform.parent != transform) highlight.transform.SetParent(transform, false);
            highlight.enabled = true;
        }
        Hover?.Invoke(true);
    }

    public void OnPointerExit(PointerEventData e)
    {
        ReleaseHighlight();
        if (isActiveAndEnabled) Hover?.Invoke(false);
    }

    private void OnDisable() => ReleaseHighlight();

    private void ReleaseHighlight()
    {
        if (highlight && highlight.transform.parent == transform) highlight.enabled = false;
    }
}
