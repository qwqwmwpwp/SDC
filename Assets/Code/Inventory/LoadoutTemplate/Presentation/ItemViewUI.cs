using RPG4.Backpack.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>按快照绘制物品，输入交给当前背包窗口。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(CanvasGroup), typeof(Image))]
    public sealed class ItemViewUI : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private Image background;
        [SerializeField] private Image icon;
        [SerializeField] private TMP_Text countLabel;
        [SerializeField] private TMP_Text nameLabel;
        [SerializeField] private CanvasGroup group;
        [SerializeField] private LoadoutFrame frame;
        [SerializeField] private Color selectedColor, selectedFrameColor;
        [SerializeField] private Color railLabelColor, opticLabelColor;
        private RectTransform rect;
        private Color normalColor, iconColor;
        private Color? normalNameColor;
        private bool cachedColor, cachedIconMetrics;
        private Vector2 iconPadding;
        private bool dragging;
        private bool selected;
        private LoadoutDragController drag;
        private static readonly BackpackTag Muzzle = new BackpackTag("GameItems.Attachments.Muzzle");
        private static readonly BackpackTag Rail = new BackpackTag("GameItems.Attachments.Optic.Mount");
        private static readonly BackpackTag Optic = new BackpackTag("GameItems.Attachments.Optic");

        public ContainerUI Owner { get; private set; }
        public ItemDisplaySnapshot Data { get; private set; }
        public RectTransform RectTransform => rect != null ? rect : (rect = (RectTransform)transform);
        private void Awake()
        {
            CacheComponents();
            if (icon) iconColor = icon.color;
            drag = GetComponentInParent<LoadoutDragController>();
        }

        private void OnDisable()
        {
            if (drag) drag.Detach(this);
            if (selected) SetSelected(false);
        }

        internal void Bind(ContainerUI owner, ItemDisplaySnapshot value, Vector2 pixelSize)
        {
            if (drag && (Owner != owner || !value.HasSameSource(Data))) drag.Detach(this);
            if (!Owner)
            {
                CacheComponents();
                group.blocksRaycasts = group.interactable = true;
                background.raycastTarget = true;
            }
            Owner = owner;
            Data = value;
            ApplyDragAppearance(value, pixelSize);
            if (drag) drag.RefreshHover(this, value);
        }

        internal void ApplyDragAppearance(ItemDisplaySnapshot value, Vector2 pixelSize)
        {
            if (!cachedIconMetrics && icon != null && icon.rectTransform != RectTransform)
            {
                iconPadding = RectTransform.rect.size - icon.rectTransform.rect.size;
                cachedIconMetrics = true;
            }
            RectTransform.sizeDelta = pixelSize;
            if (countLabel != null) countLabel.text = LoadoutArt.Amount(value);
            // 首次绑定可能早于 Awake，先保留预制体的文字本色。单列物品使用短标签。
            if (nameLabel != null)
            {
                normalNameColor ??= nameLabel.color;
                var tag = value?.ItemType ?? BackpackTag.Empty;
                var (category, tint) = tag.Name == LoadoutItemTypes.ExtractionPass ? ("凭证", LoadoutArt.Amber)
                    : tag.MatchesTag(Rail) ? ("镜座", railLabelColor)
                    : tag.MatchesTag(Optic) ? ("瞄具", opticLabelColor)
                    : (tag.MatchesTag(Muzzle) ? "枪口" : "", normalNameColor.Value);
                nameLabel.text = value != null && value.Size.x >= 2 ? value.Name : category;
                nameLabel.color = tint;
            }

            if (icon != null)
            {
                icon.sprite = value?.Icon;
                icon.enabled = value?.Icon != null;
                if (icon.rectTransform != RectTransform)
                {
                    Vector2 padding = iconPadding;
                    // 标签和数量占用各自边缘的空间。旋转只影响图标，文字仍沿屏幕方向排列。
                    float top = nameLabel && !string.IsNullOrEmpty(nameLabel.text) && value?.Size.y == 1
                        ? nameLabel.rectTransform.rect.height : 0;
                    float bottom = countLabel && !string.IsNullOrEmpty(countLabel.text) && value?.Size.y == 1
                        ? countLabel.rectTransform.rect.height * .75f : 0;
                    padding.y += top + bottom;
                    Vector2 available = Vector2.Max(Vector2.zero, pixelSize - padding);
                    icon.rectTransform.localRotation = Quaternion.Euler(0f, 0f, value != null && value.Rotated ? -90f : 0f);
                    icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = icon.rectTransform.pivot = new Vector2(.5f, .5f);
                    icon.rectTransform.anchoredPosition = Vector2.up * ((bottom - top) * .5f);
                    icon.rectTransform.sizeDelta = value != null && value.Rotated ? new Vector2(available.y, available.x) : available;
                }
            }
        }

        // 拖影只借用物品预制体的排版，不绑定容器，也不接收射线。
        internal void PrepareDragCopy()
        {
            CacheComponents();
            group.alpha = .62f;
            group.blocksRaycasts = group.interactable = background.raycastTarget = false;
            if (frame) frame.enabled = false;
            SetSelected(true);
        }

        // 源视图留在物品层，不改父节点与布局。虚线独立于图标透明度。
        internal void SetDragState(bool value)
        {
            dragging = value;
            group.blocksRaycasts = group.interactable = background.enabled = !value;
            if (icon) icon.color = value ? new Color(1, 1, 1, .23f) : iconColor;
            if (nameLabel) nameLabel.enabled = !value;
            if (countLabel) countLabel.enabled = !value;
            if (frame) frame.SetOrigin(value);
            if (!value) SetSelected(false);
        }

        private void SetSelected(bool value)
        {
            selected = value;
            CacheComponents();
            RefreshSelection();
        }

        private void CacheComponents()
        {
            if (background == null) background = GetComponent<Image>();
            if (group == null) group = GetComponent<CanvasGroup>();
            if (!cachedColor && background != null)
            {
                normalColor = background.color;
                cachedColor = true;
            }
        }

        private void RefreshSelection()
        {
            if (background != null) background.color = selected ? selectedColor : normalColor;
            if (frame) frame.Highlight(selected ? selectedFrameColor : null);
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) SetSelected(true);
            drag?.Press(this, e);
        }
        public void OnPointerUp(PointerEventData e) { if (!dragging) SetSelected(false); }
        public void OnPointerClick(PointerEventData e) => drag?.Click(this, e);
        public void OnBeginDrag(PointerEventData e) => drag?.Begin(this, e);
        public void OnDrag(PointerEventData e) => drag?.Move(this, e);
        public void OnEndDrag(PointerEventData e) => drag?.Move(this, e, true);
        public void OnPointerEnter(PointerEventData e)
        {
            if (dragging) return;
            SetSelected(true);
            if (drag) drag.Hover(this, Data);
        }
        public void OnPointerExit(PointerEventData e)
        {
            if (drag) drag.Leave(this);
            if (!dragging) SetSelected(false);
        }
    }
}
