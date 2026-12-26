using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>根据窗口快照显示容器本体、有效格和物品。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class ContainerUI : MonoBehaviour, IPointerClickHandler
    {
        [Header("容器身份")]
        [SerializeField] private ContainerKind containerType = ContainerKind.ChestRig;
        [Header("容器标题")]
        [SerializeField] private Image headerBackground;
        [SerializeField] private Color lootHeaderColor = new Color32(93, 45, 42, 235);
        [SerializeField] private TMP_Text title;
        [SerializeField] private TMP_Text capacity;
        [SerializeField] private GameObject groundHint;
        [SerializeField] private Image headerIcon;
        [SerializeField] private Sprite[] headerIcons;
        [Header("容器布局")]
        [SerializeField] private LoadoutSlotUI containerSlot;
        [SerializeField] private RectTransform gridRoot;
        [SerializeField] private RectTransform itemLayer;
        [SerializeField] private RectTransform bodyRoot;
        [SerializeField, Min(0f)] private float slotSpacing = 10f;
        [Header("格子与物品")]
        [Tooltip("用于按容器布局生成格子的预制体，根节点须挂载 CellUI。")]
        [SerializeField] private CellUI cellPrefab;
        [SerializeField] private ItemViewUI itemPrefab;
        [SerializeField] private Vector2 cellSize = new Vector2(70f, 70f);
        [SerializeField] private Vector2 spacing;
        [SerializeField] private float externalCellSize = 96f;
        [SerializeField] private ContainerGridView gridView = new ContainerGridView();
        [SerializeField] private LoadoutFrame placement;

        private ContainerDisplayProjection projection = ContainerDisplayProjection.Empty;
        private Color? normalHeaderColor;
        private LoadoutWindowSession session;
        private string groundInstructions;
        private bool canCycle;

        public ContainerKind ContainerType => containerType;
        internal string StorageTitle { get; set; }
        internal LoadoutWindowSession Session => session;
        internal ContainerDisplaySnapshot Snapshot { get; private set; }
        internal bool HasPlacementPreview => gridView.HasPlacementPreview;
        internal LoadoutSlotUI Slot => containerSlot;
        internal bool IsReady => isActiveAndEnabled && Snapshot?.IsReady == true && session?.IsActive == true;

        private ContainerGridLayout LayoutFor(ContainerDisplaySnapshot state)
        {
            var size = state?.Kind == ContainerKind.None && externalCellSize > 0 ? Vector2.one * externalCellSize : cellSize;
            return new ContainerGridLayout(gridRoot, itemLayer, bodyRoot, size, spacing);
        }

        // 隐藏容器时取消交互，保留窗口最近一次推送的数据。
        private void OnDisable()
        {
            gridView.CancelInteractions();
            containerSlot?.CancelInteraction();
            ClearFeedback();
        }

        // 接收窗口统一分派的储物区和本体更新，可分别发生变化。
        internal void BindDisplay(LoadoutWindowSession value, ContainerDisplaySnapshot grid,
            ContainerDisplaySnapshot body, bool loot = false)
        {
            if (value == null || !value.IsActive) { Disconnect(); return; }
            if (!ReferenceEquals(value, session)) Disconnect();
            session = value;
            // 个人库存可只更新格子，外部分区每次完整下发。布局只为实际显示的本体槽留位。
            bool updateBody = containerSlot && (body != null || loot);
            if (updateBody) containerSlot.gameObject.SetActive(body != null);
            if (grid != null && !grid.HasSameState(Snapshot))
            {
                GetComponentInParent<LoadoutDragController>()?.Invalidate(Snapshot?.EventSource);
                if (!ApplyGrid(grid, out string error))
                {
                    Disconnect();
                    Debug.LogWarning(error, this);
                    return;
                }
            }

            if (updateBody) containerSlot.BindDisplay(value, body);
        }

        internal void Disconnect()
        {
            if (Snapshot != null) GetComponentInParent<LoadoutDragController>()?.Invalidate(Snapshot.EventSource);
            session = null;
            Snapshot = null;
            containerSlot?.Disconnect();
            gridView.CancelInteractions();
            ClearFeedback();
            gridView.Hide();
            projection = ContainerDisplayProjection.Empty;
        }

        private bool ApplyGrid(ContainerDisplaySnapshot grid, out string error)
        {
            if (string.IsNullOrWhiteSpace(grid.Id)) return Fail("容器快照编号不能为空。", out error);
            if (grid.Kind != ContainerKind.None && !SupportedKind(grid.Kind)) return Fail("容器快照类别无效。", out error);
            var layout = LayoutFor(grid);
            if (!layout.Validate(out error) || !ValidatePrefabs(out error) ||
                !ContainerDisplayProjection.TryFromSnapshot(grid, out var next, out error)) return false;

            // 先切换快照，旧物品被回收时就不会按旧位置还原。
            Snapshot = grid;
            projection = next;
            ArrangeContents(grid);
            gridView.Render(this, layout, grid.ValidCells, projection, cellPrefab, itemPrefab);
            UpdateHeader(grid);
            ClearFeedback();
            return true;
        }

        internal bool ValidateDisplayConfiguration(out string error) =>
            LayoutFor(null).Validate(out error) && ValidatePrefabs(out error);

        private bool ValidatePrefabs(out string error)
        {
            error = null;
            if (!cellPrefab || !itemPrefab) return Fail("背包缺少格子或物品视图预制体。", out error);
            if (!headerBackground || !title || !capacity || !groundHint)
                return Fail("背包缺少标题栏、名称、容量或地面提示。", out error);
            if (!containerSlot || !bodyRoot || !placement || !gridView.HasGridLines)
                return Fail("背包缺少容器槽、主体、格线或放置描边。", out error);
            return true;
        }

        // 口袋只有一行，无本体槽的分区从左沿排起。
        private void ArrangeContents(ContainerDisplaySnapshot state)
        {
            bodyRoot.anchoredPosition = Vector2.down * headerBackground.rectTransform.rect.height;
            bool loose = !containerSlot.gameObject.activeSelf;
            var slot = containerSlot.RectTransform;
            float height = state.Kind == ContainerKind.Pocket ? cellSize.y : cellSize.y * 2 + spacing.y;
            slot.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, loose ? 0 : height);
            gridRoot.anchoredPosition = slot.anchoredPosition + Vector2.right * (loose ? 0 : slot.rect.width + slotSpacing);
        }

        private void UpdateHeader(ContainerDisplaySnapshot state)
        {
            bool loot = StorageTitle == null && (state.Kind == ContainerKind.None || state.WithdrawalOnly);
            normalHeaderColor ??= headerBackground.color;
            headerBackground.color = loot ? lootHeaderColor : normalHeaderColor.Value;
            int symbol = StorageTitle == null ? (int)state.Kind : (int)ContainerKind.Backpack;
            if (headerIcon && headerIcons != null && (uint)symbol < headerIcons.Length)
            {
                headerIcon.sprite = headerIcons[symbol];
                headerIcon.enabled = headerIcon.sprite != null;
                headerIcon.color = loot ? new Color32(255, 222, 203, 255) : LoadoutArt.Muted;
            }
            title.text = state.Kind == ContainerKind.None
                ? StorageTitle ?? (state.WithdrawalOnly ? "战利品" : "附近地面")
                : TitleFor(state.Kind);
            capacity.text = $"{projection.OccupiedCount} / {state.ValidCells.Count}";
            groundHint.SetActive(loot && !state.WithdrawalOnly);
        }

        // 复用第一栏标题中央的地面提示，名称、容量和容器类型仍由本栏数据决定。
        internal void ShowNavigation(LootPage page)
        {
            canCycle = page.Count > 1;
            var hint = groundHint.GetComponent<TMP_Text>();
            if (!hint) return;
            groundInstructions ??= hint.text;
            hint.text = canCycle ? $"[Q]  {page.Label}  {page.Index + 1}/{page.Count}  [E]" : groundInstructions;
            groundHint.SetActive(canCycle || page.Count == 1 && Snapshot?.Rules.IsGroundGrid == true);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!canCycle || eventData.pointerPressRaycast.gameObject != headerBackground.gameObject) return;
            if (eventData.button is PointerEventData.InputButton.Left or PointerEventData.InputButton.Right)
                GetComponentInParent<LoadoutWindowUI>()?.CycleLoot(eventData.button == PointerEventData.InputButton.Left);
        }

        /// <summary>恢复当前快照中的位置；已被新快照移除的物品不会重新生成。</summary>
        internal void RestoreItemVisual(string id)
        {
            if (projection.Items.TryGetValue(id, out var item))
                gridView.RestoreItem(this, LayoutFor(Snapshot), item);
        }

        internal Vector3 CellCorner(Vector2Int cell)
        {
            Vector2 offset = LayoutFor(Snapshot).ToPixel(cell);
            return gridRoot.TransformPoint(new Vector2(gridRoot.rect.xMin, gridRoot.rect.yMax) + offset);
        }

        /// <summary>将屏幕点映射到就绪面板上的有效格。</summary>
        internal bool TryResolveCell(Vector2 screen, Camera camera, out Vector2Int coordinate)
        {
            coordinate = default;
            return IsReady && LayoutFor(Snapshot).TryResolveCell(screen, camera, out coordinate)
                && projection.ContainsCell(coordinate);
        }

        /// <summary>显示拖动操作给出的占格预览。</summary>
        internal void ShowPlacement(PlacementPreview preview, Color tint)
        {
            gridView.ShowPlacement(preview);
            var layout = LayoutFor(Snapshot);
            var r = placement.rectTransform;
            r.SetAsLastSibling();
            ContainerGridLayout.SetRect(r, layout.ToPixel(preview.Origin), layout.GetItemPixelSize(preview.Size));
            placement.color = tint;
            placement.enabled = true;
        }

        /// <summary>清除网格和容器槽上的交互反馈。</summary>
        internal void ClearFeedback()
        {
            if (placement) placement.enabled = false;
            gridView.ClearFeedback();
            containerSlot?.SetFeedback(CellFeedback.Normal);
        }

        /// <summary>计算物品当前占地对应的像素尺寸。</summary>
        internal Vector2 GetItemPixelSize(Vector2Int size) => LayoutFor(Snapshot).GetItemPixelSize(size);

        /// <summary>判断类别是否属于有网格面板的容器。</summary>
        private static bool SupportedKind(ContainerKind value) => value == ContainerKind.ChestRig
            || value == ContainerKind.Pocket || value == ContainerKind.Backpack || value == ContainerKind.SafeBox;
        /// <summary>返回容器显示操作失败的原因。</summary>
        private static bool Fail(string message, out string error) { error = message; return false; }
        /// <summary>取得容器类型对应的面板标题。</summary>
        private static string TitleFor(ContainerKind kind)
        {
            switch (kind)
            {
                case ContainerKind.ChestRig: return "战术弹挂";
                case ContainerKind.Pocket: return "口袋";
                case ContainerKind.Backpack: return "背包";
                case ContainerKind.SafeBox: return "安全箱";
                default: return string.Empty;
            }
        }
    }
}
