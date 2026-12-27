using SDC.Events;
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
        private MonoBehaviour active, pressed;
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
        private LoadoutWindowSession session;
        private EventSubscription receipt;
        private int sequence, pending;
        private double deadline;
        private bool previewed, previewRotation;
        internal bool AllowEquipment { get; set; } = true;
        public bool IsDragging => active != null && pending == 0;
        public bool IsWaiting => pending != 0;
        private int cancelled = -1;
        public bool CancelledThisFrame => cancelled == Time.frameCount;
        internal LoadoutWindowSession Session => session;
        internal ItemDisplaySnapshot DraggedItem => item;

        internal void Hover(Component source, ItemDisplaySnapshot value)
        {
            if (!IsDragging && !IsWaiting && value != null) pointer?.Inspect(source, value);
        }
        internal void RefreshHover(Component source, ItemDisplaySnapshot item) => pointer?.Refresh(source, item);
        internal void Leave(Component source) => pointer?.Leave(source);
        internal void HidePointer() => pointer?.Clear();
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
                GetComponent<LoadoutWindowUI>()?.InspectWeapon(gun.Id);
            else if (quick && Keyboard.current?.ctrlKey.isPressed == true) Begin(view, e, true);
            ClearPress();
        }

        private static ItemDisplaySnapshot DataOf(MonoBehaviour view) =>
            view is LoadoutSlotUI slot ? slot.Data : ((ItemViewUI)view).Data;

        private void ClearPress()
        {
            pressed = null;
            pressSource = null;
        }

        internal void Begin(MonoBehaviour view, PointerEventData e, bool shortcut = false)
        {
            if (!isActiveAndEnabled || IsDragging || IsWaiting || view != pressed || pointerId != e.pointerId ||
                button != e.button || e.button != PointerEventData.InputButton.Left || pressSource?.IsReady != true || pressSource != SnapshotOf(view)) return;
            var window = view is LoadoutSlotUI slot ? slot.Session : ((ItemViewUI)view).Owner.Session;
            var selected = DataOf(view);
            if (selected == null || window?.IsActive != true) return;
            if (!screen) screen = GetComponent<LoadoutWindowUI>();
            if (!screen || !screen.IsOpen) return;

            HidePointer();
            active = view;
            session = window;
            source = pressSource;
            ClearPress();
            item = selected;
            plan = default;
            if (shortcut)
            {
                Point(e.position);
                plan = window.QuickTransfer(sequence + 1, source, item, AllowEquipment);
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
            plan = session.Preview(sequence + 1, source, item, target, origin);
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
            if (active == null && !IsWaiting) return;
            if (session == null || !session.IsActive || IsDragging && Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            { CancelDrag(); return; }
            if (IsWaiting && Time.unscaledTimeAsDouble >= deadline)
            { Finish("背包操作回执超时，请核对库存。"); return; }
            if (IsDragging && Keyboard.current?.rKey.wasPressedThisFrame == true)
            {
                item = item.WithRotation(!item.Rotated);
                visual.Rotate(item);
            }
            if (IsDragging) visual.ScrollAtEdge(screen);
        }

        // 鼠标松开后先占用操作编号，再发送唯一一次库存意图。
        private void Submit()
        {
            if (!session.IsActive) { Finish(); return; }
            if (!plan.Allowed)
            {
                Finish(target == null && plan.Failure.Code == LoadoutResultCode.Unknown ? "没有有效落点。" : Describe(plan.Failure));
                return;
            }
            pending = sequence = plan.Intent.RequestId;
            pointer?.Action("等待确认…", LoadoutArt.Muted);
            deadline = Time.unscaledTimeAsDouble + 8;
            var bus = EventBus.Global;
            receipt = bus.Subscribe<LoadoutOperationResult>(LoadoutChannels.OperationCompleted, session, this, OnResult);
            bus.Publish(LoadoutChannels.OperationRequested, session, plan.Intent);
        }

        // 主机本机可以同步返回，远端等待同一会话和编号的回执。
        private void OnResult(LoadoutOperationResult result)
        {
            if (pending == result.RequestId)
                Finish(result.Code == LoadoutResultCode.Success ? null : result.Reason);
        }

        // 权威数据改变拖动的来源或当前目标时，撤回旧版本预览。
        internal void Invalidate(object address)
        {
            if (!active || address == null || !ReferenceEquals(source.EventSource, address) &&
                !ReferenceEquals(target?.EventSource, address)) return;
            ReleaseVisual();
        }

        // 先到的库存更新可能移除来源图标。提交后只撤销表现，继续等原会话和请求号的回执。
        internal void Detach(MonoBehaviour view)
        {
            Leave(view);
            if (pressed == view) ClearPress();
            if (active == view) ReleaseVisual();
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
            if (IsDragging || IsWaiting) cancelled = Time.frameCount;
            Finish();
        }

        // 所有结束路径共用同一次解绑，后到的旧回执不再生效。
        private void Finish(string reason = null)
        {
            if (active == null && !IsWaiting) return;
            EndVisual();
            pending = 0;
            receipt.Dispose();
            previewed = false;
            item = null;
            source = target = null;
            session = null;
            plan = default;
            targetOrigin = default;
            HidePointer();
            if (!string.IsNullOrEmpty(reason)) pointer?.Action(reason, LoadoutArt.Red, 1.6f);
        }

        // 失焦时释放拖动。
        private void OnApplicationFocus(bool focused) { if (!focused) CancelDrag(); }
        // 停用窗口控件时收起拖影和提示。
        private void OnDisable() { CancelDrag(); HidePointer(); }
        private void OnDestroy() => visual.Dispose();
    }
}
