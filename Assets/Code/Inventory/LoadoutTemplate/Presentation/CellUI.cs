using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>格子只显示反馈，空白处的拖动由事件系统交给上层滚动区。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(Image))]
    public sealed class CellUI : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private Image background;
        [SerializeField] private Color hoveredColor = new Color(0.65f, 0.8f, 1f, 0.25f);
        [SerializeField] private Color allowedColor = new Color(0.2f, 0.85f, 0.45f, 0.45f);
        [SerializeField] private Color blockedColor = new Color(1f, 0.25f, 0.25f, 0.45f);
        private RectTransform rect;
        private Color normalColor;
        private bool cachedColor;
        public ContainerUI Owner { get; private set; }
        public RectTransform RectTransform => rect != null ? rect : (rect = (RectTransform)transform);

        private void Awake()
        {
            if (background != null) background.raycastTarget = true;
            SetFeedback(CellFeedback.Normal);
        }

        internal void Bind(ContainerUI owner) => Owner = owner;

        public void SetFeedback(CellFeedback feedback)
        {
            CacheColor();
            Color color = feedback == CellFeedback.Allowed ? allowedColor
                : feedback == CellFeedback.Blocked ? blockedColor : hoveredColor;
            if (background != null)
                background.color = feedback == CellFeedback.Normal ? normalColor : color;
        }

        private void CacheColor()
        {
            if (cachedColor || background == null) return;
            normalColor = background.color;
            cachedColor = true;
        }

        public void OnPointerEnter(PointerEventData e)
        {
            if (Owner == null || !Owner.HasPlacementPreview) SetFeedback(CellFeedback.Hovered);
        }
        public void OnPointerExit(PointerEventData e)
        {
            if (Owner == null || !Owner.HasPlacementPreview) SetFeedback(CellFeedback.Normal);
        }
    }
}
