using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>负责拖动物品的布局、光标命中与原位恢复。</summary>
    internal sealed class LoadoutDragVisual : IDisposable
    {
        private readonly MonoBehaviour host;
        internal Component Source => host;
        private GameObject ghost;
        private ContainerDisplaySnapshot pressed;
        private readonly LoadoutSlotUI slot;
        private RectTransform rect;
        private Quaternion slotIconRotation;
        private readonly Func<ContainerDisplaySnapshot> readSnapshot;
        private readonly Func<ItemDisplaySnapshot> readItem;
        private readonly Action<bool> setDragging;
        private readonly Action restoreLatest;
        private readonly List<RaycastResult> hits = new List<RaycastResult>();
        private LoadoutDragController controller;
        private LoadoutWindowSession session;
        private bool moving;
        private ContainerDisplaySnapshot source;
        private ItemDisplaySnapshot item;
        private Transform originalParent;
        private int originalSibling;
        private Vector2 originalAnchorMin, originalAnchorMax, originalPivot, originalSize, grabOffset;
        private Vector3 originalPosition, originalScale;
        private Quaternion originalRotation;
        private RectTransform movementLayer;
        private Camera movementCamera;
        private ScrollRect sourceScroll, targetScroll;
        private bool sourceScrollEnabled, targetScrollEnabled, restoring;
        private int pointerId;
        private Vector2 lastPosition;
        private Vector2Int grabbedCell;

        // 格内物品直接移动自己的视图，并保留还原其布局所需的绑定。
        internal LoadoutDragVisual(ItemViewUI host, RectTransform rect,
            Func<ContainerDisplaySnapshot> readSnapshot, Func<ItemDisplaySnapshot> readItem, Action<bool> setDragging,
            Action restoreLatest = null)
        {
            this.host = host;
            this.rect = rect;
            this.readSnapshot = readSnapshot;
            this.readItem = readItem;
            this.setDragging = setDragging;
            this.restoreLatest = restoreLatest;
        }

        // 固定装备槽只提供物品数据和原图标的显隐，临时图标在开始拖动后创建。
        internal LoadoutDragVisual(LoadoutSlotUI slot)
        {
            this.slot = slot;
            host = slot;
            readSnapshot = () => slot.Snapshot;
            readItem = () => slot.Data;
            setDragging = slot.SetDragState;
        }

        // 更新控件当前所属窗口，换窗时先归还旧拖动。
        internal void Bind(LoadoutWindowSession value)
        {
            if (ReferenceEquals(session, value)) return;
            Cancel();
            pressed = null;
            session = value;
        }

        // 按下与点击之间若发生拖动、换页或来源更新，不对替换进来的物品发出操作。
        internal void Press(PointerEventData e) => pressed = e.button == PointerEventData.InputButton.Right ||
            Keyboard.current?.ctrlKey.isPressed == true ? readSnapshot() : null;

        internal void Click(PointerEventData pointer)
        {
            var from = pressed;
            pressed = null;
            if (from == null || moving || pointer.dragging || !host.isActiveAndEnabled ||
                session?.IsActive != true || !ReferenceEquals(from, readSnapshot())) return;
            var selected = readItem();
            if (pointer.button == PointerEventData.InputButton.Right && selected?.IsGun == true)
                host.GetComponentInParent<LoadoutWindowUI>()?.InspectWeapon(selected.Id);
            else if (pointer.button == PointerEventData.InputButton.Left && Keyboard.current?.ctrlKey.isPressed == true)
                host.GetComponentInParent<LoadoutDragController>()?.QuickTransfer(this, session, from, selected, pointer.position);
        }

        // 取得拖动权后创建槽位图标或移出格内物品，抓取偏移按各自的移动轴心计算。
        internal void Begin(PointerEventData pointer)
        {
            if (moving || session == null || !session.IsActive || pointer == null
                || pointer.button != PointerEventData.InputButton.Left || !host.isActiveAndEnabled) return;
            pressed = null;
            controller = host.GetComponentInParent<LoadoutDragController>();
            if (controller == null) return;
            Canvas canvas = host.GetComponentInParent<Canvas>();
            movementLayer = controller.Layer;
            if (movementLayer == null && canvas != null) movementLayer = canvas.rootCanvas.transform as RectTransform;
            if (movementLayer == null || movementLayer.IsChildOf(host.transform)) return;
            source = readSnapshot();
            item = readItem();
            if (!controller.Begin(this, session, source, item)) return;
            moving = true;
            pointerId = pointer.pointerId;
            lastPosition = pointer.position;
            Canvas movementCanvas = movementLayer.GetComponentInParent<Canvas>();
            movementCamera = movementCanvas != null && movementCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? movementCanvas.worldCamera : null;
            PauseSourceScroll();
            if (slot != null)
            {
                ghost = LoadoutFrame.AddDashed(slot.transform, LoadoutArt.Muted).gameObject;
                rect = slot.CreateDragIcon(movementLayer, item.Icon);
                slotIconRotation = rect.localRotation;
                SetSlotIconRotation(item);
                grabOffset = pointer.position - RectTransformUtility.WorldToScreenPoint(movementCamera, rect.position);
            }
            else
            {
                SaveTransform();
                // 只保留不参与命中的来源图像，实际物品仍由当前快照控制。
                var image = LoadoutArt.Child<Image>(originalParent, "拖动来源");
                ghost = image.gameObject;
                image.sprite = item.Icon;
                image.preserveAspect = true;
                image.color = new Color(1f, 1f, 1f, .23f);
                var shadow = image.rectTransform;
                shadow.anchorMin = shadow.anchorMax = originalAnchorMin;
                shadow.anchoredPosition = rect.anchoredPosition + new Vector2(originalSize.x, -originalSize.y) * .5f;
                shadow.sizeDelta = item.Rotated ? new Vector2(originalSize.y, originalSize.x) : originalSize;
                shadow.localRotation = Quaternion.Euler(0, 0, item.Rotated ? -90 : 0);
                LoadoutFrame.AddDashed(shadow, LoadoutArt.Muted);
                Vector3 corner = rect.TransformPoint(new Vector3(rect.rect.xMin, rect.rect.yMax, 0f));
                grabOffset = pointer.position - RectTransformUtility.WorldToScreenPoint(pointer.pressEventCamera, corner);
                // 记录抓住的那一格。地面和随身格距不同，屏幕像素偏移只用于自由移动。
                Vector2 size = rect.rect.size;
                RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, pointer.pressPosition,
                    pointer.pressEventCamera, out var point);
                grabbedCell = new Vector2Int(GrabIndex(point.x - rect.rect.xMin, size.x, item.Size.x),
                    GrabIndex(rect.rect.yMax - point.y, size.y, item.Size.y));
                rect.SetParent(movementLayer, true);
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
                rect.sizeDelta = size;
                rect.SetAsLastSibling();
            }
            setDragging(true);
            MoveAndReport(lastPosition);
        }

        private static int GrabIndex(float offset, float length, int count) =>
            Mathf.Clamp(Mathf.CeilToInt(offset * count / length - .0001f) - 1, 0, count - 1);

        // 更新当前指针对应的预览。
        internal void Move(PointerEventData pointer)
        {
            if (!Owns(pointer)) return;
            lastPosition = pointer.position;
            MoveAndReport(lastPosition);
        }

        // 用最终落点申请一次移动。
        internal void End(PointerEventData pointer)
        {
            if (!Owns(pointer)) return;
            Move(pointer);
            if (moving) controller.Submit(this);
        }

        // 当前窗口关闭或原视图失效时还原外观。
        internal void CheckAvailability()
        {
            if (moving && (!session.IsActive || !Application.isFocused ||
                (slot == null && (originalParent == null || !originalParent.gameObject.activeInHierarchy)))) Cancel();
        }

        // 只取消本视图已取得的拖动。
        internal void Cancel() { if (moving && !restoring) controller.ReleaseVisual(this); }

        // 过滤其他指针及按键。
        private bool Owns(PointerEventData pointer) => moving && pointer != null && pointer.pointerId == pointerId
            && pointer.button == PointerEventData.InputButton.Left;

        // 应用旋转后的物品图像并按新尺寸重新探测目标。
        internal void Rotate(ItemDisplaySnapshot rotated)
        {
            if (slot != null)
                SetSlotIconRotation(rotated);
            else if (host is ItemViewUI view)
            {
                grabbedCell = rotated.Rotated
                    ? new Vector2Int(rotated.Size.x - 1 - grabbedCell.y, grabbedCell.x)
                    : new Vector2Int(grabbedCell.y, rotated.Size.y - 1 - grabbedCell.x);
                view.ApplyDragAppearance(rotated, view.Owner != null ? view.Owner.GetItemPixelSize(rotated.Size) : originalSize);
            }
            MoveAndReport(lastPosition);
        }

        // 用规则快照的朝向绕图标中心旋转，落点中心保持稳定。
        private void SetSlotIconRotation(ItemDisplaySnapshot rotated) =>
            rect.localRotation = slotIconRotation * Quaternion.Euler(0f, 0f, rotated.Rotated ? -90f : 0f);

        // 记录格内物品移到画布前的布局。
        private void SaveTransform()
        {
            originalParent = rect.parent;
            originalSibling = rect.GetSiblingIndex();
            originalAnchorMin = rect.anchorMin;
            originalAnchorMax = rect.anchorMax;
            originalPivot = rect.pivot;
            originalSize = rect.sizeDelta;
            originalPosition = rect.anchoredPosition3D;
            originalScale = rect.localScale;
            originalRotation = rect.localRotation;
        }

        // 通过固定事件来源找到滚动区，拖动结束后恢复原来的开关。
        private void PauseSourceScroll()
        {
            sourceScroll = host.GetComponentInParent<ScrollRect>();
            if (sourceScroll != null)
            {
                sourceScrollEnabled = sourceScroll.enabled;
                sourceScroll.StopMovement();
                sourceScroll.enabled = false;
            }
        }

        // 拖动期间按视口内的距离加速。即使指针静止，格子滚过它时也要重新判定落点。
        internal void ScrollAtEdge(LoadoutWindowUI screen)
        {
            var scroll = targetScroll;
            if (!moving || !Application.isFocused || !scroll || !scroll.gameObject.activeInHierarchy ||
                !screen || !screen.IsExternal(scroll) || !scroll.vertical || !scroll.viewport || !scroll.content) return;
            if (!(scroll == sourceScroll ? sourceScrollEnabled : targetScrollEnabled)) return;

            Rect bounds = scroll.viewport.rect;
            float overflow = scroll.content.rect.height - bounds.height;
            if (overflow <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                scroll.viewport, lastPosition, movementCamera, out var point) || !bounds.Contains(point)) return;
            float band = Mathf.Min(64f, bounds.height * .15f);
            float direction = Mathf.Clamp01(1f - (bounds.yMax - point.y) / band)
                - Mathf.Clamp01(1f - (point.y - bounds.yMin) / band);
            if (direction == 0f) return;

            // ScrollRect 暂停时直接移动内容，避免设置归一化位置逐帧强制重建整个画布。
            float current = scroll.verticalNormalizedPosition;
            float next = Mathf.Clamp01(current + direction * 720f * Mathf.Min(Time.unscaledDeltaTime, .05f) / overflow);
            if (Mathf.Approximately(current, next)) return;
            scroll.content.anchoredPosition += Vector2.up * ((current - next) * overflow);
            if (scroll.verticalScrollbar) scroll.verticalScrollbar.SetValueWithoutNotify(next);
            MoveAndReport(lastPosition);
        }

        /// <summary>移动拖动视图，按实际落点上报命中的槽位或网格坐标。</summary>
        private void MoveAndReport(Vector2 position)
        {
            if (movementLayer == null) { Cancel(); return; }
            controller.Point(position);
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(movementLayer,
                position - grabOffset, movementCamera, out Vector2 local))
                rect.position = movementLayer.TransformPoint(local);
            // 只命中鼠标所在的容器。以原图左上角探测会误选相邻的口袋或装备槽。
            LoadoutSlotUI targetSlot = null;
            ContainerUI targetGrid = null;
            Vector2Int origin = Vector2Int.zero;
            ScrollRect scroll = null;
            EventSystem system = EventSystem.current;
            if (system != null)
            {
                var pointer = new PointerEventData(system) { position = position };
                hits.Clear();
                system.RaycastAll(pointer, hits);
                if (hits.Count > 0 && hits[0].gameObject != null)
                {
                    GameObject hit = hits[0].gameObject;
                    LoadoutSlotUI slot = hit.GetComponentInParent<LoadoutSlotUI>();
                    if (slot != null && slot.isActiveAndEnabled && ReferenceEquals(slot.Session, session))
                        targetSlot = slot;
                    else
                    {
                        CellUI cell = hit.GetComponentInParent<CellUI>();
                        ItemViewUI other = hit.GetComponentInParent<ItemViewUI>();
                        ContainerUI owner = cell != null ? cell.Owner : other != null ? other.Owner : null;
                        Camera camera = hits[0].module != null ? hits[0].module.eventCamera : null;
                        if (owner != null && owner.IsReady && ReferenceEquals(owner.Session, session)
                            && owner.TryResolveCell(position, camera, out origin))
                        {
                            targetGrid = owner;
                            if (!source.IsSlot) origin = Vector2Int.Max(Vector2Int.zero, origin - grabbedCell);
                        }
                    }
                    scroll = hit.GetComponentInParent<ScrollRect>();
                }
            }
            // 同栏拖动和分区标题、间隙也要保留当前滚动区，避免滚到网格边界就停止。
            SetTargetScroll(scroll && scroll.transform.IsChildOf(controller.transform) ? scroll : null);
            if (targetGrid && host is ItemViewUI view)
            {
                var targetSize = targetGrid.GetItemPixelSize(controller.DraggedItem.Size);
                if (rect.sizeDelta != targetSize) view.ApplyDragAppearance(controller.DraggedItem, targetSize);
                // 跨网格时按目标格距吸附，下一次命中仍从原始鼠标抓取点计算。
                rect.position = targetGrid.CellCorner(origin);
                var edge = rect.TransformPoint(new Vector2(rect.rect.xMax, rect.rect.yMin));
                controller.Point(RectTransformUtility.WorldToScreenPoint(movementCamera, edge));
            }
            controller.Preview(targetSlot, targetGrid, origin);
        }

        private void SetTargetScroll(ScrollRect value)
        {
            if (targetScroll == value) return;
            if (targetScroll != null && targetScroll != sourceScroll) targetScroll.enabled = targetScrollEnabled;
            targetScroll = value;
            if (targetScroll == null || targetScroll == sourceScroll) return;
            targetScrollEnabled = targetScroll.enabled;
            targetScroll.StopMovement();
            targetScroll.enabled = false;
        }

        // 移除槽位的临时图标，或还原格内物品的布局，并释放滚动区。
        internal void Restore()
        {
            if (restoring || !moving) return;
            restoring = true;
            moving = false;
            try
            {
                if (ghost)
                {
                    ghost.SetActive(false);
                    UnityEngine.Object.Destroy(ghost);
                    ghost = null;
                }
                if (slot != null)
                {
                    if (rect != null)
                    {
                        rect.gameObject.SetActive(false);
                        UnityEngine.Object.Destroy(rect.gameObject);
                        rect = null;
                    }
                }
                else if (rect != null && originalParent != null)
                {
                    rect.SetParent(originalParent, false);
                    rect.anchorMin = originalAnchorMin;
                    rect.anchorMax = originalAnchorMax;
                    rect.pivot = originalPivot;
                    rect.sizeDelta = originalSize;
                    rect.anchoredPosition3D = originalPosition;
                    rect.localScale = originalScale;
                    rect.localRotation = originalRotation;
                    rect.SetSiblingIndex(originalSibling);
                }
                else if (rect != null) rect.gameObject.SetActive(false);
                setDragging(false);
                if (host is ItemViewUI itemView && item != null) itemView.ApplyDragAppearance(item, originalSize);
                ContainerDisplaySnapshot latest = readSnapshot();
                if (latest != null && source != null && (latest.Revision != source.Revision
                    || !ReferenceEquals(latest.EventSource, source.EventSource)))
                    restoreLatest?.Invoke();
                if (sourceScroll != null) sourceScroll.enabled = sourceScrollEnabled;
                SetTargetScroll(null);
            }
            finally
            {
                source = null;
                item = null;
                movementLayer = null;
                originalParent = null;
                sourceScroll = null;
                restoring = false;
            }
        }

        // 视图停用时释放交互与缓存。
        public void Dispose()
        {
            Cancel();
            session = null;
            pressed = null;
            source = null;
            item = null;
        }
    }
}
