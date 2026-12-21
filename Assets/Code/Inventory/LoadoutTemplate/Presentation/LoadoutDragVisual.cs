using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>负责拖动物品的布局、光标命中与原位恢复。</summary>
    internal sealed class LoadoutDragVisual : IDisposable
    {
        private readonly MonoBehaviour host;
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
        internal void Bind(object value)
        {
            if (ReferenceEquals(session, value)) return;
            Cancel();
            session = value as LoadoutWindowSession;
        }

        // 取得拖动权后创建槽位图标或移出格内物品，抓取偏移按各自的移动轴心计算。
        internal void Begin(PointerEventData pointer)
        {
            if (moving || session == null || !session.IsActive || pointer == null
                || pointer.button != PointerEventData.InputButton.Left || !host.isActiveAndEnabled) return;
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
                rect = slot.CreateDragIcon(movementLayer, item.Icon);
                slotIconRotation = rect.localRotation;
                SetSlotIconRotation(item);
                grabOffset = pointer.position - RectTransformUtility.WorldToScreenPoint(movementCamera, rect.position);
            }
            else
            {
                SaveTransform();
                Vector3 corner = rect.TransformPoint(new Vector3(rect.rect.xMin, rect.rect.yMax, 0f));
                grabOffset = pointer.position - RectTransformUtility.WorldToScreenPoint(pointer.pressEventCamera, corner);
                Vector2 size = rect.rect.size;
                rect.SetParent(movementLayer, true);
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
                rect.sizeDelta = size;
                rect.SetAsLastSibling();
            }
            setDragging(true);
            MoveAndReport(lastPosition);
        }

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
                view.ApplyDragAppearance(rotated, view.Owner != null ? view.Owner.GetItemPixelSize(rotated.Size) : originalSize);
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

        /// <summary>移动拖动视图，按实际落点上报命中的槽位或网格坐标。</summary>
        private void MoveAndReport(Vector2 position)
        {
            if (movementLayer == null) { Cancel(); return; }
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(movementLayer,
                position - grabOffset, movementCamera, out Vector2 local))
                rect.position = movementLayer.TransformPoint(local);
            // 格子物品使用左上角内侧作为原点，槽位物品使用图像中心定位。
            float x = source.IsSlot ? rect.rect.center.x : rect.rect.xMin + .01f;
            float y = source.IsSlot ? rect.rect.center.y : rect.rect.yMax - .01f;
            Vector2 probe = RectTransformUtility.WorldToScreenPoint(movementCamera,
                rect.TransformPoint(new Vector3(x, y, 0f)));
            LoadoutSlotUI targetSlot = null;
            ContainerUI targetGrid = null;
            Vector2Int origin = Vector2Int.zero;
            ScrollRect scroll = null;
            EventSystem system = EventSystem.current;
            if (system != null)
            {
                var pointer = new PointerEventData(system) { position = probe };
                // 大件物品横跨数格，拖到单个装备槽时按鼠标所在位置选槽，
                // 放入网格时仍以物品左上角判定真实占格。
                if (!source.IsSlot)
                {
                    pointer.position = position;
                    hits.Clear();
                    system.RaycastAll(pointer, hits);
                    var under = hits.Count == 0 ? null : hits[0].gameObject.GetComponentInParent<LoadoutSlotUI>();
                    if (under && under.isActiveAndEnabled && ReferenceEquals(under.Session, session))
                    {
                        SetTargetScroll(under.GetComponentInParent<ScrollRect>());
                        controller.Preview(under, null, Vector2Int.zero);
                        return;
                    }
                    pointer.position = probe;
                }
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
                            && owner.TryResolveCell(probe, camera, out origin))
                        targetGrid = owner;
                    }
                    scroll = hit.GetComponentInParent<ScrollRect>();
                }
            }
            SetTargetScroll(targetSlot != null || targetGrid != null ? scroll : null);
            controller.Preview(targetSlot, targetGrid, origin);
        }

        private void SetTargetScroll(ScrollRect value)
        {
            if (value == sourceScroll) value = null;
            if (targetScroll == value) return;
            if (targetScroll != null) targetScroll.enabled = targetScrollEnabled;
            targetScroll = value;
            if (targetScroll == null) return;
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
            source = null;
            item = null;
        }
    }
}
