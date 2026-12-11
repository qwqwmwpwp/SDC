using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>十类装备槽共用的显示与输入组件，接收规则来自数据端点快照。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(Image), typeof(CanvasGroup))]
    public class LoadoutSlotUI : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IBeginDragHandler,
        IDragHandler, IEndDragHandler, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private Image background;
        [SerializeField] private Image icon;
        [SerializeField] private Image highlight;
        [SerializeField] private CanvasGroup group;
        [SerializeField] private Color hoveredColor = new Color(.45f, .7f, 1f, .3f);
        [SerializeField] private Color allowedColor = new Color(.2f, .85f, .45f, .45f);
        [SerializeField] private Color blockedColor = new Color(1f, .25f, .25f, .45f);
        private RectTransform rect;
        private Color normalColor;
        private bool cachedColor, dragging, hasPreview;
        private bool presentationVisible = true, visibleBlocksRaycasts, visibleInteractable;
        private float visibleAlpha;
        private LoadoutDragVisual interaction;

        public RectTransform RectTransform => rect != null ? rect : (rect = (RectTransform)transform);
        public object Session { get; private set; }
        public ContainerDisplaySnapshot Snapshot { get; private set; }
        public ItemDisplaySnapshot Data => Snapshot != null && Snapshot.Items.Count > 0 ? Snapshot.Items[0] : null;

        protected virtual void Awake()
        {
            CacheComponents();
            if (background != null) background.raycastTarget = true;
            if (icon != null) icon.raycastTarget = false;
            if (highlight != null) highlight.raycastTarget = false;
            if (Snapshot == null) Apply(null);
            SetFeedback(CellFeedback.Normal);
        }

        // 视图隐藏时恢复被拖动物品的外观。
        protected virtual void OnDisable()
        {
            interaction?.Dispose();
            hasPreview = false;
            SetDragState(false);
            SetDimmed(false);
            SetFeedback(CellFeedback.Normal);
        }

        // 还原当前拖动状态。
        public void CancelInteraction()
        {
            interaction?.Cancel();
            SetDragState(false);
            SetFeedback(CellFeedback.Normal);
        }

        // 清空槽位显示和输入。
        public void Disconnect() => BindDisplay(null, null);

        // 从窗口推送的只读槽位快照更新图标。
        internal void BindDisplay(LoadoutWindowSession session, ContainerDisplaySnapshot state)
        {
            if (ReferenceEquals(Session, session) && (state == null ? Snapshot == null : state.HasSameState(Snapshot))) return;
            GetComponentInParent<LoadoutDragController>()?.Invalidate(Snapshot?.EventSource);
            CancelInteraction();
            Session = session;
            Snapshot = state;
            Apply(Data?.Icon);
            BindInteraction();
        }

        // 对当前落点显示允许或拒绝反馈。
        internal void Preview(PlacementPreview? preview)
        {
            hasPreview = preview.HasValue;
            SetFeedback(!hasPreview ? CellFeedback.Normal : preview.Value.Allowed ? CellFeedback.Allowed : CellFeedback.Blocked);
        }

        // 由槽位接收指针事件，拖动层单独绘制当前物品。
        private void BindInteraction()
        {
            if (interaction == null)
                interaction = new LoadoutDragVisual(this);
            interaction.Bind(Session);
        }

        // 以槽内图标的实际大小和位置创建随指针移动的图像，底板仍可接收落点。
        internal RectTransform CreateDragIcon(RectTransform layer, Sprite sprite)
        {
            RectTransform source = icon != null ? icon.rectTransform : RectTransform;
            var image = new GameObject("装备拖动图标", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.gameObject.layer = layer.gameObject.layer;
            image.raycastTarget = false;
            image.sprite = sprite;
            image.preserveAspect = true;
            if (icon != null)
            {
                image.color = icon.color;
                image.material = icon.material;
            }
            var preview = image.rectTransform;
            preview.SetParent(source, false);
            preview.sizeDelta = source.rect.size;
            preview.anchoredPosition = Vector2.zero;
            preview.SetParent(layer, true);
            return preview;
        }

        public void Apply(Sprite value)
        {
            if (icon == null) return;
            icon.sprite = value;
            icon.preserveAspect = true;
            icon.gameObject.SetActive(value != null);
        }

        public void SetFeedback(CellFeedback feedback)
        {
            CacheComponents();
            Color color = feedback == CellFeedback.Allowed ? allowedColor
                : feedback == CellFeedback.Blocked ? blockedColor : hoveredColor;
            if (highlight != null)
            {
                highlight.enabled = feedback != CellFeedback.Normal;
                highlight.color = color;
            }
            else if (background != null)
                background.color = feedback == CellFeedback.Normal ? normalColor : color;
        }

        public void SetDimmed(bool value)
        {
            CacheComponents();
            if (group == null) return;
            float alpha = value ? .35f : 1f;
            if (presentationVisible) group.alpha = alpha;
            else { visibleAlpha = alpha; group.alpha = 0f; }
        }

        /// <summary>仅隐藏显示与输入，保留物体及全部布局占位。</summary>
        protected void SetPresentationVisible(bool value)
        {
            if (presentationVisible == value) return;
            CancelInteraction();
            CacheComponents();
            if (group != null)
            {
                if (!value)
                {
                    visibleAlpha = group.alpha;
                    visibleBlocksRaycasts = group.blocksRaycasts;
                    visibleInteractable = group.interactable;
                    group.alpha = 0f;
                    group.blocksRaycasts = false;
                    group.interactable = false;
                }
                else
                {
                    group.alpha = visibleAlpha;
                    group.blocksRaycasts = visibleBlocksRaycasts;
                    group.interactable = visibleInteractable;
                }
            }
            presentationVisible = value;
        }

        // 绑定仍可更新槽内图标，拖动期间只暂停图标绘制。
        public void SetDragState(bool value)
        {
            if (dragging == value) return;
            dragging = value;
            if (icon != null) icon.enabled = !value;
        }

        private void CacheComponents()
        {
            if (background == null) background = GetComponent<Image>();
            if (group == null) group = GetComponent<CanvasGroup>();
            if (cachedColor || background == null) return;
            normalColor = background.color;
            cachedColor = true;
        }

        public void OnPointerDown(PointerEventData e) { }
        public void OnPointerUp(PointerEventData e) { }
        public void OnBeginDrag(PointerEventData e)
        {
            if (!presentationVisible) return;
            BindInteraction();
            interaction.Begin(e);
        }
        public void OnDrag(PointerEventData e) => interaction?.Move(e);
        public void OnEndDrag(PointerEventData e) => interaction?.End(e);
        public void OnPointerEnter(PointerEventData e) { if (presentationVisible && !dragging && !hasPreview) SetFeedback(CellFeedback.Hovered); }
        public void OnPointerExit(PointerEventData e) { if (presentationVisible && !dragging && !hasPreview) SetFeedback(CellFeedback.Normal); }
    }
}
