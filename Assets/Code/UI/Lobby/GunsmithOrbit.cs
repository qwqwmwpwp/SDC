using System;
using UnityEngine;
using UnityEngine.EventSystems;

// 只有模型显示区接受轨道操作。滚轮在不同输入后端可能是 1 或 120。
internal sealed class GunsmithOrbit : MonoBehaviour, IDragHandler, IScrollHandler, IPointerClickHandler
{
    internal GunsmithStage Stage;
    internal Action Dismiss;

    public void OnDrag(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left || Stage == null) return;
        Dismiss();
        var rect = (RectTransform)transform;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position, e.pressEventCamera, out var now);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position - e.delta, e.pressEventCamera, out var before);
        Stage.Rotate(now - before);
    }

    public void OnScroll(PointerEventData e)
    {
        if (Stage == null) return;
        Dismiss();
        Stage.Zoom(Mathf.Clamp(e.scrollDelta.y, -1, 1));
    }

    public void OnPointerClick(PointerEventData e) => Dismiss();
}
