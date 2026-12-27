using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;

namespace RPG4.LoadoutTemplate
{
    // 一个窗口只持有一次拖动，移动和预览都在本地显示数据上完成。
    [DisallowMultipleComponent]
    public sealed class LoadoutDragController : MonoBehaviour
    {
        [SerializeField] private RectTransform dragLayer;
        [SerializeField] private LoadoutPointer pointer;
        private LoadoutWindowUI screen;
        private readonly LoadoutDragVisual visual = new();
        private MonoBehaviour active, pressed, hovered;
        private (LoadoutWindowSession session, string endpoint, string item) hoverBinding;
        private Vector2 hoverPosition;
        private ContainerDisplaySnapshot pressSource;
        private int pointerId;
        private PointerEventData.InputButton button;
        private bool quick;
        private ContainerDisplaySnapshot source, target;
        private ItemDisplaySnapshot item;
        private LoadoutDropPlan plan;
        private LoadoutSlotUI highlightedSlot;
        private ContainerUI highlightedGrid;
        private Vector2Int targetOrigin;
        private bool previewed, previewRotation;
        internal bool AllowEquipment { get; set; } = true;
        private int cancelled = -1;
        internal bool CancelledThisFrame => cancelled == Time.frameCount;
        internal LoadoutWindowSession Session => screen ? screen.Session : null;
        private bool IsWaiting => Session?.IsWaiting == true;
        internal bool IsDragging => active != null && !IsWaiting;
        internal ItemDisplaySnapshot DraggedItem => item;

        private void Awake() => screen = GetComponent<LoadoutWindowUI>();

        // 悬停按逻辑编号延续。补弹会复制条目，网络同步也可能重建同一地面分区。
        internal void Hover(MonoBehaviour view, Vector2 position)
        {
            if (IsDragging || IsWaiting || SnapshotOf(view) is not { IsReady: true } snapshot) return;
            if (hovered) Leave(hovered);
            hovered = view;
            hoverPosition = position;
            var value = DataOf(view);
            hoverBinding = (Session, snapshot.Id, value?.Id);
            SetHovered(view, true);
            pointer?.Inspect(view, value);
        }

        // 整批视图和滚动位置更新后，只复核仍在悬停的那一个控件。
        internal void RefreshHover()
        {
            if (!hovered) return;
            var snapshot = SnapshotOf(hovered);
            var value = DataOf(hovered);
            var hit = visual.Hit(Mouse.current?.position.ReadValue() ?? hoverPosition).gameObject;
            if (snapshot?.IsReady != true || hoverBinding != (Session, snapshot.Id, value?.Id) ||
                !hit || !hit.transform.IsChildOf(hovered.transform))
                Leave(hovered);
            else pointer?.Inspect(hovered, value);
        }

        internal bool IsHovered(MonoBehaviour view) => hovered == view;
        private static void SetHovered(MonoBehaviour view, bool value)
        {
            if (view is LoadoutSlotUI slot) slot.SetHovered(value);
            else ((ItemViewUI)view).SetSelected(value);
        }

        internal void Leave(MonoBehaviour view)
        {
            if (view != hovered) return;
            hovered = null;
            hoverBinding = default;
            SetHovered(view, false);
            pointer?.Leave();
        }

        internal void HidePointer()
        {
            if (hovered) Leave(hovered);
            pointer?.Clear();
        }
        internal void Point(Vector2 position) => pointer?.Point(position);

        // 按下的位置和快照必须匹配。来源换页或被重绑后，旧指针不能操作新物品。
        private static ContainerDisplaySnapshot SnapshotOf(MonoBehaviour view) => view switch
        {
            ItemViewUI cell when cell.Owner && cell.Owner.IsReady => cell.Owner.Snapshot,
            LoadoutSlotUI slot => slot.Snapshot,
            _ => null
        };

        internal void Press(MonoBehaviour view, PointerEventData e)
        {
            if (IsDragging || IsWaiting) return;
            ClearPress();
            if (view is ItemViewUI cell && e.button == PointerEventData.InputButton.Left) cell.SetSelected(true);
            pressed = view;
            pointerId = e.pointerId;
            button = e.button;
            pressSource = SnapshotOf(view);
            quick = Keyboard.current?.ctrlKey.isPressed == true;
        }

        internal void Click(MonoBehaviour view, PointerEventData e)
        {
            if (e.dragging || pressed != view || pointerId != e.pointerId || button != e.button) return;
            if (button == PointerEventData.InputButton.Right && pressSource?.IsReady == true &&
                pressSource == SnapshotOf(view) && DataOf(view) is { IsGun: true } gun)
                screen?.InspectWeapon(gun.Id);
            else if (quick && Keyboard.current?.ctrlKey.isPressed == true) Begin(view, e, true);
            ClearPress();
        }

        private static ItemDisplaySnapshot DataOf(MonoBehaviour view) =>
            view is LoadoutSlotUI slot ? slot.Data : ((ItemViewUI)view).Data;

        private void ClearPress()
        {
            if (pressed is ItemViewUI view && view && view != hovered) view.SetSelected(false);
            pressed = null;
            pressSource = null;
        }

        internal void Begin(MonoBehaviour view, PointerEventData e, bool shortcut = false)
        {
            if (!isActiveAndEnabled || IsDragging || IsWaiting || view != pressed || pointerId != e.pointerId ||
                button != e.button || e.button != PointerEventData.InputButton.Left || pressSource?.IsReady != true || pressSource != SnapshotOf(view)) return;
            var window = view is LoadoutSlotUI slot ? slot.Session : ((ItemViewUI)view).Owner.Session;
            var selected = DataOf(view);
            if (selected == null || window?.IsActive != true || window != Session || !screen.IsOpen) return;

            HidePointer();
            active = view;
            source = pressSource;
            ClearPress();
            item = selected;
            plan = default;
            if (shortcut)
            {
                Point(e.position);
                plan = window.QuickTransfer(source, item, AllowEquipment);
                Submit();
            }
            else visual.Show(this, dragLayer, view, e);
        }

        internal void Move(MonoBehaviour view, PointerEventData e, bool end = false)
        {
            if (active != view || !IsDragging || e.pointerId != pointerId || e.button != PointerEventData.InputButton.Left) return;
            visual.Move(e.position);
            if (end && IsDragging) Submit();
        }

        private static string Describe(LoadoutFailure failure) => failure.Code switch
        {
            LoadoutResultCode.RevisionConflict => "库存已更新，请重新选择",
            LoadoutResultCode.ItemReserved => "物品正在使用，请稍后再试",
            LoadoutResultCode.RuleRejected => "此位置不接受该物品",
            _ => failure.Reason
        };

        // 只在本次拖动的实际目标、快照、位置或朝向变化时重新判定放置。
        internal void Preview(LoadoutSlotUI slot, ContainerUI grid, Vector2Int origin)
        {
            if (!IsDragging) return;
            var snapshot = slot != null ? slot.Snapshot : grid?.Snapshot;
            if (previewed && highlightedSlot == slot && highlightedGrid == grid &&
                ReferenceEquals(target, snapshot) && targetOrigin == origin && previewRotation == item.Rotated)
                return;

            ClearHighlight();
            previewed = true;
            previewRotation = item.Rotated;
            highlightedSlot = slot;
            highlightedGrid = grid;
            target = snapshot;
            targetOrigin = origin;
            plan = default;
            if (target == null || !target.IsReady)
            {
                pointer?.Action("移至可用位置", LoadoutArt.Muted);
                return;
            }
            plan = Session.Preview(source, item, target, origin);
            Color color = !plan.Allowed ? LoadoutArt.Red : plan.Action == DropAction.Swap ? LoadoutArt.Amber : LoadoutArt.Mint;
            if (plan.Action != DropAction.DropContainer)
            {
                var preview = new PlacementPreview(plan.Allowed, origin, item.Size);
                highlightedSlot?.Preview(preview);
                highlightedGrid?.ShowPlacement(preview, color);
                highlightedSlot?.Outline(color);
            }
            pointer?.Action(plan.Allowed ? Hint(plan.Action) : Describe(plan.Failure), color);
        }

        private static string Hint(DropAction action) => action switch
        {
            DropAction.Swap => "松开交换",
            DropAction.DropContainer => "松开放下容器",
            DropAction.PickUp => "松开拾取",
            DropAction.Store => "松开入库",
            DropAction.Withdraw => "松开取出",
            DropAction.Discard => "松开丢弃",
            _ => "松开放置"
        };

        // 清除上一个槽位或容器的落点反馈。
        private void ClearHighlight()
        {
            highlightedSlot?.Preview(null);
            highlightedGrid?.ClearFeedback();
            highlightedSlot = null;
            highlightedGrid = null;
        }

        // 预览阶段响应旋转、取消和窗口失效。
        private void Update()
        {
            if (!IsDragging) return;
            if (Session?.IsActive != true || Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            { CancelDrag(); return; }
            if (Keyboard.current?.rKey.wasPressedThisFrame == true)
            {
                item = item.WithRotation(!item.Rotated);
                visual.Rotate(item);
            }
            if (IsDragging) visual.ScrollAtEdge(screen);
        }

        // 拖放和快捷存取都只提交预览通过的原计划。
        private void Submit()
        {
            if (!plan.Allowed)
            {
                Finish(target == null && plan.Failure.Code == LoadoutResultCode.Unknown ? "没有有效落点。" : Describe(plan.Failure));
                return;
            }
            pointer?.Action("等待确认…", LoadoutArt.Muted);
            if (Session?.TrySubmit(plan) != true) Finish("背包操作已失效，请重新选择。");
        }

        // 窗口只转交当前会话已核对过的结果。
        internal void ShowResult(LoadoutOperationResult result) =>
            Finish(result.Code == LoadoutResultCode.Success ? null : result.Reason);

        // 按下和拖动都绑定旧快照。同物品仍可悬停，但不能继续执行旧版本的操作。
        internal void Invalidate(object address)
        {
            if (address == null) return;
            if (ReferenceEquals(pressSource?.EventSource, address)) ClearPress();
            if (!active || !ReferenceEquals(source.EventSource, address) &&
                !ReferenceEquals(target?.EventSource, address)) return;
            ReleaseVisual();
        }

        // 先到的库存更新可能移除来源图标。提交后只撤销表现，继续等原会话和请求号的回执。
        internal void Detach(MonoBehaviour view)
        {
            Leave(view);
            if (pressed == view) ClearPress();
            if (active == view || highlightedSlot == view) ReleaseVisual();
        }

        private void ReleaseVisual()
        {
            if (IsWaiting) EndVisual();
            else CancelDrag();
        }

        private void EndVisual()
        {
            active = null;
            ClearHighlight();
            visual.Hide();
        }

        // 外部刷新或用户取消时撤销当前拖动。
        public void CancelDrag()
        {
            ClearPress();
            if (IsDragging) cancelled = Time.frameCount;
            if (item != null) Finish();
        }

        private void Finish(string reason = null)
        {
            EndVisual();
            previewed = false;
            item = null;
            source = target = null;
            plan = default;
            targetOrigin = default;
            HidePointer();
            if (!string.IsNullOrEmpty(reason)) pointer?.Action(reason, LoadoutArt.Red, 1.6f);
        }

        // 失焦或控件停用只撤销表现，已提交的操作继续由窗口会话等待。
        private void OnApplicationFocus(bool focused) { if (!focused) CancelDrag(); }
        private void OnDisable() { CancelDrag(); HidePointer(); }
        private void OnDestroy() => visual.Dispose();
    }
}
