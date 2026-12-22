using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>十类装备槽共用的显示与输入组件，接收规则来自数据端点快照。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(Image))]
    public sealed class LoadoutSlotUI : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IBeginDragHandler,
        IDragHandler, IEndDragHandler, IPointerEnterHandler, IPointerExitHandler
    {
        [SerializeField] private Image background;
        [SerializeField] private Image icon;
        [SerializeField] private Image highlight;
        [SerializeField] private LoadoutFrame frame;
        [SerializeField] private Color hoveredColor = new Color(.45f, .7f, 1f, .3f);
        [SerializeField] private Color allowedColor = new Color(.2f, .85f, .45f, .45f);
        [SerializeField] private Color blockedColor = new Color(1f, .25f, .25f, .45f);
        [SerializeField] private TMPro.TMP_Text title, amount;
        private string caption, slotNumber;
        private Sprite placeholder;
        private LoadoutDragController drag;
        private bool held;
        private RectTransform rect;

        private Color normalColor;
        private bool cachedColor, dragging, hasPreview;
        private LoadoutDragVisual interaction;

        internal void SetEquipment(LoadoutEquipmentSlotId id, Sprite empty)
        {
            caption = id switch
            {
                LoadoutEquipmentSlotId.Helmet => "头盔",
                LoadoutEquipmentSlotId.BodyArmor => "护甲",
                LoadoutEquipmentSlotId.SecondaryWeapon => "副武器",
                LoadoutEquipmentSlotId.MeleeWeapon => "近战",
                LoadoutEquipmentSlotId.PrimaryWeapon1 => "1   主武器",
                _ => "2   主武器"
            };
            slotNumber = id == LoadoutEquipmentSlotId.PrimaryWeapon1 ? "1   "
                : id == LoadoutEquipmentSlotId.PrimaryWeapon2 ? "2   " : "";
            placeholder = empty;
            Refresh();
        }

        internal void SetHeld(bool value)
        {
            held = value;
            if (!hasPreview) Outline(value ? LoadoutArt.Mint : null);
        }

        internal void Outline(Color? color)
        {
            if (frame) frame.Highlight(color);
        }

        public RectTransform RectTransform => rect != null ? rect : (rect = (RectTransform)transform);
        internal LoadoutWindowSession Session { get; private set; }
        public ContainerDisplaySnapshot Snapshot { get; private set; }
        public ItemDisplaySnapshot Data => Snapshot != null && Snapshot.Items.Count > 0 ? Snapshot.Items[0] : null;

        private void Awake()
        {
            CacheComponents();
            drag = GetComponentInParent<LoadoutDragController>();
            if (background != null) background.raycastTarget = true;
            if (icon != null) icon.raycastTarget = false;
            if (highlight != null) highlight.raycastTarget = false;
            if (Snapshot == null) Refresh();
            SetFeedback(CellFeedback.Normal);
        }

        // 视图隐藏时恢复被拖动物品的外观。
        private void OnDisable()
        {
            if (drag) drag.Leave(this);
            interaction?.Dispose();
            hasPreview = false;
            SetDragState(false);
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
            Refresh();
            if (drag) drag.RefreshHover(this, Data);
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

        private void Refresh()
        {
            var value = Data?.Icon;
            if (icon == null) return;
            if (title) title.text = Data?.IsGun == true ? slotNumber + Data.Name : caption;
            if (amount) amount.text = LoadoutArt.Amount(Data);
            icon.sprite = value ? value : placeholder;
            icon.color = value ? Color.white : new Color(.56f, .68f, .75f, .108f);
            icon.preserveAspect = true;
            icon.gameObject.SetActive(icon.sprite != null);
        }

        public void SetFeedback(CellFeedback feedback)
        {
            CacheComponents();
            Outline(feedback == CellFeedback.Hovered ? LoadoutArt.Amber : held ? LoadoutArt.Mint : null);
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

        // 拖动时保留原槽的虚影，提交后的快照决定实际外观。
        internal void SetDragState(bool value)
        {
            if (dragging == value) return;
            dragging = value;
            if (frame) frame.enabled = !value;
            if (icon && Data != null) icon.color = value ? new Color(1, 1, 1, .22f) : Color.white;
        }

        private void CacheComponents()
        {
            if (background == null) background = GetComponent<Image>();
            if (cachedColor || background == null) return;
            normalColor = background.color;
            cachedColor = true;
        }

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            BindInteraction();
            interaction.Press();
        }
        public void OnPointerClick(PointerEventData e) => interaction?.Click(e);
        public void OnBeginDrag(PointerEventData e)
        {
            BindInteraction();
            interaction.Begin(e);
        }
        public void OnDrag(PointerEventData e) => interaction?.Move(e);
        public void OnEndDrag(PointerEventData e) => interaction?.End(e);
        public void OnPointerEnter(PointerEventData e)
        {
            if (dragging || hasPreview) return;
            SetFeedback(CellFeedback.Hovered);
            if (drag) drag.Hover(this, Data);
        }
        public void OnPointerExit(PointerEventData e)
        {
            if (drag) drag.Leave(this);
            if (!dragging && !hasPreview) SetFeedback(CellFeedback.Normal);
        }
    }
}
