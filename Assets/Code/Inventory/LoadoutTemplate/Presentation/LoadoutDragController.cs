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
        private int sequence, pending;
        private double deadline;
        private bool canDrop, previewed, previewRotation;
        public bool IsDragging => active != null && pending == 0;
        public bool IsWaiting => pending != 0;
        private int cancelled = -1;
        public bool CancelledThisFrame => cancelled == Time.frameCount;
        public string LockedItemId => item?.Id;
        public Vector2Int SourceOrigin => item?.Origin ?? Vector2Int.zero;
        public Vector2Int TargetOrigin => targetOrigin;
        public string Feedback { get; private set; } = string.Empty;
        internal RectTransform Layer => dragLayer;

        // 仅用已显示的来源快照取得本次拖动的控制权。
        internal bool Begin(LoadoutDragVisual view, LoadoutWindowSession window, ContainerDisplaySnapshot from, ItemDisplaySnapshot selected)
        {
            if (!isActiveAndEnabled || active != null || IsWaiting || window == null || !window.IsActive || from == null || !from.IsReady || selected == null)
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
            if (active == null && !IsWaiting) return;
            if (session == null || !session.IsActive || Keyboard.current?.escapeKey.wasPressedThisFrame == true)
            { CancelDrag(); return; }
            if (IsWaiting && Time.unscaledTimeAsDouble >= deadline)
            { Finish("背包操作回执超时，请核对库存。"); return; }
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
            deadline = Time.unscaledTimeAsDouble + 8;
            session.Completed += OnResult;
            session.Submit(CreateIntent(pending));
        }

        // 主机本机可以同步返回，远端等待同一会话和编号的回执。
        private void OnResult(int requestId, LoadoutResultCode code, string reason)
        {
            if (pending == requestId) Finish(code == LoadoutResultCode.Success ? "操作完成。" : reason);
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
            Finish("操作已取消。");
        }

        // 先释放交互，再还原布局，防止还原引发重复提交。
        private void Finish(string reason)
        {
            if (active == null && !IsWaiting) return;
            LoadoutDragVisual view = active;
            active = null;
            pending = 0;
            previewed = false;
            if (session != null) session.Completed -= OnResult;
            ClearHighlight();
            Feedback = reason;
            item = targetItem = null;
            source = target = null;
            session = null;
            canDrop = false;
            targetOrigin = default;
            view?.Restore();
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
