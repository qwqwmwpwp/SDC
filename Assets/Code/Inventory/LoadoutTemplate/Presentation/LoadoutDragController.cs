using SDC.Events;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RPG4.LoadoutTemplate
{
    // 一个窗口只持有一次拖动，移动和预览都在本地显示数据上完成。
    [DisallowMultipleComponent]
    public sealed class LoadoutDragController : MonoBehaviour
    {
        [SerializeField] private RectTransform dragLayer;
        [SerializeField] private LoadoutPointer pointer;
        private LoadoutWindowUI screen;
        private bool fromOutside;
        private LoadoutDragVisual active;
        private ContainerDisplaySnapshot source, target;
        private ItemDisplaySnapshot item, targetItem;
        private LoadoutSlotUI highlightedSlot;
        private ContainerUI highlightedGrid;
        private Vector2Int targetOrigin;
        private LoadoutWindowSession session;
        private EventSubscription receipt;
        private int sequence, pending;
        private double deadline;
        private bool canDrop, previewed, previewRotation;
        public bool IsDragging => active != null && pending == 0;
        public bool IsWaiting => pending != 0;
        private int cancelled = -1;
        public bool CancelledThisFrame => cancelled == Time.frameCount;
        private string failureReason;
        internal RectTransform Layer => dragLayer;
        internal ItemDisplaySnapshot DraggedItem => item;

        internal void Hover(Component source, ItemDisplaySnapshot value)
        {
            if (!IsDragging && !IsWaiting && value != null) pointer?.Inspect(source, value);
        }
        internal void RefreshHover(Component source, ItemDisplaySnapshot item) => pointer?.Refresh(source, item);
        internal void Leave(Component source) => pointer?.Leave(source);
        internal void HidePointer() => pointer?.Clear();
        internal void Point(Vector2 position) => pointer?.Point(position);

        // 仅用已显示的来源快照取得本次拖动的控制权。
        internal bool Begin(LoadoutDragVisual view, LoadoutWindowSession window, ContainerDisplaySnapshot from, ItemDisplaySnapshot selected)
        {
            if (!isActiveAndEnabled || active != null || IsWaiting || window == null || !window.IsActive || from == null || !from.IsReady || selected == null)
                return false;
            if (!screen) screen = GetComponent<LoadoutWindowUI>();
            fromOutside = screen && screen.IsExternal(view.Source);
            HidePointer();
            active = view;
            session = window;
            source = from;
            item = selected;
            failureReason = null;
            return true;
        }

        // 快捷存取复用拖放的会话、校验与回执。只选空位，局内丢弃始终需要主动拖到地面。
        internal void QuickTransfer(LoadoutDragVisual view, LoadoutWindowSession window, ContainerDisplaySnapshot from,
            ItemDisplaySnapshot selected, Vector2 position)
        {
            if (!Begin(view, window, from, selected)) return;
            Point(position);
            if (!screen || !screen.IsOpen) { Finish(); return; }
            if (!fromOutside && !screen.IsLobby) { Finish("快捷拾取仅用于地面和战利品"); return; }
            if (!fromOutside && !LoadoutOperations.CanEnterWarehouse(source.Rules, item.Id, out var failure))
            { Finish(Describe(failure)); return; }
            canDrop = FindQuickTarget();
            if (!canDrop && failureReason == null)
                failureReason = !fromOutside ? "本页仓库没有足够的连续空格"
                    : item.IsContainer ? "没有对应的空容器槽" : "随身空间不足，请整理或手动放置";
            Submit(view);
        }

        // 保险箱由玩家手动管理。None 是整备仓库的无本体网格，仅在入库时参与。
        private static readonly ContainerKind[] QuickStorage =
            { ContainerKind.Backpack, ContainerKind.ChestRig, ContainerKind.Pocket, ContainerKind.None };

        private bool FindQuickTarget()
        {
            var grids = GetComponentsInChildren<ContainerUI>();
            foreach (var kind in QuickStorage)
            foreach (var grid in grids)
            {
                if (!grid.IsReady || !ReferenceEquals(grid.Session, session) || grid.Snapshot.Kind != kind
                    || screen.IsExternal(grid) == fromOutside) continue;
                target = grid.Snapshot;
                if (target.WithdrawalOnly || target.RejectContainers && item.IsContainer) continue;
                if (FindSpace()) return true;
                if (item.Size.x == item.Size.y) continue;
                var original = item;
                item = original.WithRotation(!original.Rotated);
                if (FindSpace()) return true;
                item = original;
            }
            if (!fromOutside) return false;
            // 格子放不下时才考虑空装备槽，绝不替换已装备物品。
            targetOrigin = Vector2Int.zero;
            foreach (var slot in GetComponentsInChildren<LoadoutSlotUI>())
            {
                if (!slot.isActiveAndEnabled || !ReferenceEquals(slot.Session, session) || screen.IsExternal(slot)
                    || slot.Snapshot?.IsReady != true || slot.Data != null) continue;
                target = slot.Snapshot;
                if (Evaluate(out var failure)) return true;
                if (failure.Code != LoadoutResultCode.RuleRejected) failureReason = Describe(failure);
            }
            return false;
        }

        private bool FindSpace()
        {
            foreach (var origin in target.ValidCells)
            {
                if (FindTargetItem(target, origin) != null) continue;
                targetOrigin = origin;
                if (Evaluate(out var failure)) return true;
                if (failure.Code == LoadoutResultCode.CapacityExceeded) continue;
                // 占用、权限和标签限制不会随候选坐标改变。
                if (failure.Code != LoadoutResultCode.RuleRejected) failureReason = Describe(failure);
                break;
            }
            return false;
        }

        private bool Evaluate(out LoadoutFailure failure) =>
            LoadoutOperations.TryEvaluateDetailed(source.Rules, target.Rules, CreateIntent(0), out failure);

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
            targetItem = null;
            canDrop = false;
            if (target == null || !target.IsReady)
            {
                failureReason = "没有有效落点。";
                pointer?.Action("移至可用位置", LoadoutArt.Muted);
                return;
            }
            // 整包落地创建独立本体槽，指针下已有的散物不作为交换对象。
            bool dropContainer = item.IsContainer && target.Rules.IsGroundGrid;
            if (!dropContainer) targetItem = FindTargetItem(target, origin);
            canDrop = Evaluate(out var failure);
            failureReason = canDrop ? null : Describe(failure);
            if (dropContainer)
            {
                pointer?.Action(canDrop ? "松开放下容器" : failureReason, canDrop ? LoadoutArt.Mint : LoadoutArt.Red);
                return;
            }
            var preview = new PlacementPreview(canDrop, origin, item.Size);
            highlightedSlot?.Preview(preview);
            bool swap = canDrop && targetItem != null;
            Color color = !canDrop ? LoadoutArt.Red : swap ? LoadoutArt.Amber : LoadoutArt.Mint;
            highlightedGrid?.ShowPlacement(preview, color);
            highlightedSlot?.Outline(color);
            bool toOutside = screen && screen.IsExternal(slot ? (Component)slot : grid);
            string verb = swap ? "交换" : fromOutside == toOutside ? "放置"
                : toOutside ? (screen.IsLobby ? "入库" : "丢弃")
                : screen.IsLobby ? "取出" : "拾取";
            pointer?.Action(canDrop ? "松开" + verb : failureReason, color);
        }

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
                active.Rotate(item);
            }
            if (IsDragging) active.ScrollAtEdge(screen);
        }

        // 鼠标松开后先占用操作编号，再发送唯一一次库存意图。
        internal void Submit(LoadoutDragVisual view)
        {
            if (!ReferenceEquals(view, active) || !IsDragging) return;
            if (!canDrop || !session.IsActive) { Finish(failureReason); return; }
            pending = ++sequence;
            pointer?.Action("等待确认…", LoadoutArt.Muted);
            deadline = Time.unscaledTimeAsDouble + 8;
            var bus = EventBus.Global;
            receipt = bus.Subscribe<LoadoutOperationResult>(LoadoutChannels.OperationCompleted, session, this, OnResult);
            bus.Publish(LoadoutChannels.OperationRequested, session, CreateIntent(pending));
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
            if (IsDragging && address != null && (ReferenceEquals(source.EventSource, address)
                || ReferenceEquals(target?.EventSource, address))) CancelDrag();
        }

        // 主机的状态包可能先于回执移除来源视图。释放图标后继续等待操作结果，不能把成功移动误报为取消。
        internal void ReleaseVisual(LoadoutDragVisual view)
        {
            if (!ReferenceEquals(view, active)) return;
            if (!IsWaiting) { CancelDrag(); return; }
            active = null;
            ClearHighlight();
            view.Restore();
        }

        // 外部刷新或用户取消时撤销当前拖动。
        public void CancelDrag()
        {
            if (IsDragging || IsWaiting) cancelled = Time.frameCount;
            Finish();
        }

        // 先释放交互，再还原布局，防止还原引发重复提交。
        private void Finish(string reason = null)
        {
            if (active == null && !IsWaiting) return;
            LoadoutDragVisual view = active;
            active = null;
            pending = 0;
            receipt.Dispose();
            previewed = false;
            ClearHighlight();
            item = targetItem = null;
            source = target = null;
            session = null;
            canDrop = false;
            targetOrigin = default;
            view?.Restore();
            HidePointer();
            if (!string.IsNullOrEmpty(reason)) pointer?.Action(reason, LoadoutArt.Red, 1.6f);
        }

        // 失焦时释放拖动。
        private void OnApplicationFocus(bool focused) { if (!focused) CancelDrag(); }
        // 停用窗口控件时恢复布局。
        private void OnDisable() { CancelDrag(); HidePointer(); }

        /// <summary>排除拖动物品自身，在目标槽位或完整占格范围内查找交换对象。</summary>
        private ItemDisplaySnapshot FindTargetItem(ContainerDisplaySnapshot snapshot, Vector2Int origin)
        {
            if (snapshot.IsSlot) return snapshot.Items.Count > 0
                && !(ReferenceEquals(source.EventSource, snapshot.EventSource) && snapshot.Items[0].Id == item.Id) ? snapshot.Items[0] : null;
            foreach (ItemDisplaySnapshot candidate in snapshot.Items)
            {
                if (ReferenceEquals(source.EventSource, snapshot.EventSource) && candidate.Id == item.Id) continue;
                if (Overlaps(origin, item.Size, candidate.Origin, candidate.Size)) return candidate;
            }
            return null;
        }

        /// <summary>按当前物品朝向、目标位置和两端版本构造放置意图。</summary>
        private LoadoutDropIntent CreateIntent(int requestId) => new LoadoutDropIntent(requestId,
            source.Id, target.Id, item.Id, targetItem?.Id,
            item.Origin, targetOrigin, targetItem?.Origin ?? Vector2Int.zero, source.Revision, target.Revision, item.Rotated);

        private static bool Overlaps(Vector2Int a, Vector2Int aSize, Vector2Int b, Vector2Int bSize) =>
            (long)a.x < (long)b.x + bSize.x && (long)b.x < (long)a.x + aSize.x
            && (long)a.y < (long)b.y + bSize.y && (long)b.y < (long)a.y + aSize.y;
    }
}
