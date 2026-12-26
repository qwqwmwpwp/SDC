using RPG4.Backpack.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>物品显示与输入入口；绑定物品上下文后，将输入交给独立交换器解释。</summary>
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
        private Color normalColor;
        private Color? normalNameColor;
        private bool cachedColor, cachedIconMetrics;
        private Vector2 iconPadding;
        private bool dragging;
        private bool selected;
        private LoadoutDragVisual interaction;
        private LoadoutDragController drag;
        private static readonly BackpackTag Muzzle = new BackpackTag("GameItems.Attachments.Muzzle");
        private static readonly BackpackTag Rail = new BackpackTag("GameItems.Attachments.Optic.Mount");
        private static readonly BackpackTag Optic = new BackpackTag("GameItems.Attachments.Optic");

        public ContainerUI Owner { get; private set; }
        public ItemDisplaySnapshot Data { get; private set; }
        public RectTransform RectTransform => rect != null ? rect : (rect = (RectTransform)transform);
        private void Awake()
        {
            drag = GetComponentInParent<LoadoutDragController>();
            ConfigureRaycasts();
            RefreshSelection();
        }

        private void OnEnable() => BindInteraction();
        private void Update() => interaction?.CheckAvailability();

        public void CancelInteraction()
        {
            interaction?.Cancel();
            SetDragState(false);
        }

        private void OnDisable()
        {
            if (drag) drag.Leave(this);
            interaction?.Dispose();
            SetDragState(false);
        }

        private void OnDestroy() => interaction?.Dispose();

        internal void Bind(ContainerUI owner, ItemDisplaySnapshot value, Vector2 pixelSize)
        {
            if (Owner != owner || !value.HasSameSource(Data)) CancelInteraction();
            Owner = owner;
            Data = value;
            BindInteraction();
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
                var (category, tint) = tag.Name == RoleLoadoutController.ExtractionPassType ? ("凭证", LoadoutArt.Amber)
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

        // 拖动时源图标需穿透射线，避免遮挡目标格。
        internal void SetDragState(bool value)
        {
            dragging = value;
            if (group) group.alpha = value ? .62f : 1;
            if (frame) frame.enabled = !value;
            if (!value && selected) SetSelected(false);
            ConfigureRaycasts();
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

        private void ConfigureRaycasts()
        {
            CacheComponents();
            bool receiveInput = !dragging;
            if (group != null) { group.blocksRaycasts = receiveInput; group.interactable = receiveInput; }
            if (background != null) background.raycastTarget = receiveInput;
        }

        private void RefreshSelection()
        {
            if (background != null) background.color = selected ? selectedColor : normalColor;
            if (frame) frame.Highlight(selected ? selectedFrameColor : null);
        }

        private void BindInteraction()
        {
            if (interaction == null)
                interaction = new LoadoutDragVisual(this, RectTransform,
                    () => Owner != null && Owner.IsReady ? Owner.Snapshot : null,
                    () => Data, SetDragState,
                    () => { if (Owner != null && Data != null) Owner.RestoreItemVisual(Data.Id); });
            interaction.Bind(Owner?.Session);
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left) SetSelected(true);
            interaction?.Press(e);
        }
        public void OnPointerClick(PointerEventData e) => interaction?.Click(e);
        public void OnPointerUp(PointerEventData e) { if (!dragging) SetSelected(false); }
        public void OnBeginDrag(PointerEventData e)
        {
            BindInteraction();
            interaction.Begin(e);
        }
        public void OnDrag(PointerEventData e) => interaction?.Move(e);
        public void OnEndDrag(PointerEventData e) => interaction?.End(e);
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
