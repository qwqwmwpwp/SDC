using RPG4.Backpack.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RPG4.LoadoutTemplate
{
    // 一个窗口只持有一次拖动，移动和预览都在本地显示数据上完成。
    [DisallowMultipleComponent]
    public sealed class LoadoutDragController : MonoBehaviour
    {
        [SerializeField] private RectTransform dragLayer;
        private LoadoutDragVisual active;
        private ContainerDisplaySnapshot source, target;
        private ItemDisplaySnapshot item, targetItem;
        private LoadoutSlotUI highlightedSlot;
        private ContainerUI highlightedGrid;
        private Vector2Int targetOrigin;
        private LoadoutWindowSession session;
        private EventSubscription resultSubscription;
        private int sequence, pending;
        private bool canDrop, previewed, previewRotation;
        public bool IsDragging => active != null && pending == 0;
        public bool IsWaiting => pending != 0;
        public string LockedItemId => item?.Id;
        public Vector2Int SourceOrigin => item?.Origin ?? Vector2Int.zero;
        public Vector2Int TargetOrigin => targetOrigin;
        public string Feedback { get; private set; } = string.Empty;
        internal RectTransform Layer => dragLayer;

        // 仅用已显示的来源快照取得本次拖动的控制权。
        internal bool Begin(LoadoutDragVisual view, LoadoutWindowSession window, ContainerDisplaySnapshot from, ItemDisplaySnapshot selected)
        {
            if (!isActiveAndEnabled || active != null || window == null || !window.IsActive || from == null || !from.IsReady || selected == null)
                return false;
            active = view;
            session = window;
            source = from;
            item = selected;
            Feedback = string.Empty;
            return true;
        }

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
            if (target == null || !target.IsReady) { Feedback = "没有有效落点。"; return; }
            targetItem = FindTargetItem(target, origin);
            canDrop = LoadoutOperations.TryEvaluateDetailed(source.Rules, target.Rules, CreateIntent(0), out LoadoutFailure failure);
            Feedback = canDrop ? (targetItem == null ? "允许放置。" : "允许交换。") : failure.Reason;
            var preview = new PlacementPreview(canDrop, Feedback, origin, item.Size);
            highlightedSlot?.Preview(preview);
            highlightedGrid?.ShowPlacement(preview);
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
            if (active == null) return;
            if (session == null || !session.IsActive || Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            { CancelDrag(); return; }
            if (IsDragging && Keyboard.current?.rKey.wasPressedThisFrame == true)
            {
                item = item.WithRotation(!item.Rotated);
                active.Rotate(item);
            }
        }

        // 鼠标松开后先占用操作编号，再发送唯一一次库存意图。
        internal void Submit(LoadoutDragVisual view)
        {
            if (!ReferenceEquals(view, active) || !IsDragging) return;
            if (!canDrop || !session.IsActive) { Finish(Feedback); return; }
            pending = ++sequence;
            resultSubscription = EventBus.Global.Subscribe<LoadoutOperationResult>(
                LoadoutChannels.OperationCompleted, session, this, OnResult);
            var request = new LoadoutOperationRequest(session, pending, source.EventSource,
                target.EventSource, CreateIntent(pending));
            EventBus.Global.Publish(LoadoutChannels.OperationRequested, session, request);
            if (pending == request.RequestId) Finish("背包会话未响应。");
        }

        // 处理当前操作的同步回执。
        private void OnResult(LoadoutOperationResult result)
        {
            if (pending != 0 && pending == result.RequestId && ReferenceEquals(session, result.Session))
                Finish(result.Success ? "操作完成。" : result.Reason);
        }

        // 权威数据改变拖动的来源或当前目标时，撤回旧版本预览。
        internal void Invalidate(object address)
        {
            if (IsDragging && address != null && (ReferenceEquals(source.EventSource, address)
                || ReferenceEquals(target?.EventSource, address))) CancelDrag();
        }

        // 外部刷新或用户取消时撤销当前拖动。
        public void CancelDrag() => Finish("操作已取消。");

        // 先释放交互，再还原布局，防止还原引发重复提交。
        private void Finish(string reason)
        {
            if (active == null) return;
            LoadoutDragVisual view = active;
            active = null;
            pending = 0;
            previewed = false;
            resultSubscription.Dispose();
            ClearHighlight();
            Feedback = reason;
            item = targetItem = null;
            source = target = null;
            session = null;
            canDrop = false;
            targetOrigin = default;
            view.Restore();
        }

        // 失焦时释放拖动。
        private void OnApplicationFocus(bool focused) { if (!focused) CancelDrag(); }
        // 停用窗口控件时恢复布局。
        private void OnDisable() => CancelDrag();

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
            LoadoutDragKind.Item, source.Id, target.Id, item.Id, targetItem?.Id,
            item.Origin, targetOrigin, targetItem?.Origin ?? Vector2Int.zero, source.Revision, target.Revision, item.Rotated);

        private static bool Overlaps(Vector2Int a, Vector2Int aSize, Vector2Int b, Vector2Int bSize) =>
            (long)a.x < (long)b.x + bSize.x && (long)b.x < (long)a.x + aSize.x
            && (long)a.y < (long)b.y + bSize.y && (long)b.y < (long)a.y + aSize.y;
    }
}
