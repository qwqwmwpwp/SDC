using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>每个窗口只跟踪一次拖动。网格与装备共用指针命中，分别复用物品排版与槽内图标。</summary>
    internal sealed class LoadoutDragVisual : IDisposable
    {
        private readonly List<RaycastResult> hits = new();
        private EventSystem input;
        private PointerEventData probe;
        private LoadoutDragController controller;
        private RectTransform movementLayer, rect;
        private Camera movementCamera;
        private ItemViewUI sourceItem, copy, template;
        private LoadoutSlotUI sourceSlot;
        private Image icon;
        private Quaternion slotRotation;
        private Vector2 grabOffset, lastPosition;
        private Vector2Int grabbedCell;
        private ScrollRect sourceScroll, targetScroll;
        private bool sourceScrollEnabled, targetScrollEnabled;

        internal void Show(LoadoutDragController window, RectTransform layer, MonoBehaviour host, PointerEventData pointer)
        {
            controller = window;
            movementLayer = layer;
            if (!movementLayer && host.GetComponentInParent<Canvas>() is Canvas root)
                movementLayer = (RectTransform)root.rootCanvas.transform;
            if (!movementLayer || movementLayer.IsChildOf(host.transform)) { window.CancelDrag(); return; }

            var canvas = movementLayer.GetComponentInParent<Canvas>();
            movementCamera = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            sourceScroll = host.GetComponentInParent<ScrollRect>();
            if (sourceScroll)
            {
                sourceScrollEnabled = sourceScroll.enabled;
                sourceScroll.StopMovement();
                sourceScroll.enabled = false;
            }

            var item = window.DraggedItem;
            sourceSlot = host as LoadoutSlotUI;
            sourceItem = host as ItemViewUI;
            if (sourceSlot)
            {
                // 预览围绕槽内图标中心旋转。真实槽底继续接收目标命中。
                if (!icon)
                {
                    icon = new GameObject("装备拖影", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                    icon.gameObject.layer = movementLayer.gameObject.layer;
                    icon.raycastTarget = false;
                    icon.preserveAspect = true;
                }
                var original = sourceSlot.Icon;
                icon.sprite = item.Icon;
                icon.material = original ? original.material : null;
                icon.color = original ? original.color : Color.white;
                var anchor = original ? original.rectTransform : sourceSlot.RectTransform;
                rect = icon.rectTransform;
                rect.SetParent(anchor, false);
                rect.localScale = Vector3.one;
                rect.localRotation = Quaternion.identity;
                rect.sizeDelta = anchor.rect.size;
                rect.anchoredPosition3D = Vector3.zero;
                rect.SetParent(movementLayer, true);
                slotRotation = rect.localRotation;
                RotateIcon(item);
                grabOffset = pointer.position - RectTransformUtility.WorldToScreenPoint(movementCamera, rect.position);
                sourceSlot.SetDragState(true);
            }
            else
            {
                // 从原始预制体而非已变形的图标复用排版，保留文字、弹量及图标边距。
                if (!copy || template != sourceItem.Owner.ItemPrefab)
                {
                    if (copy) UnityEngine.Object.Destroy(copy.gameObject);
                    template = sourceItem.Owner.ItemPrefab;
                    copy = UnityEngine.Object.Instantiate(template, movementLayer);
                }
                rect = copy.RectTransform;
                var original = sourceItem.RectTransform;
                var size = original.rect.size;
                copy.PrepareDragCopy();
                copy.ApplyDragAppearance(item, size);
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
                var corner = original.TransformPoint(new Vector2(original.rect.xMin, original.rect.yMax));
                grabOffset = pointer.position - RectTransformUtility.WorldToScreenPoint(pointer.pressEventCamera, corner);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(original, pointer.pressPosition,
                    pointer.pressEventCamera, out var point);
                grabbedCell = new Vector2Int(GrabIndex(point.x - original.rect.xMin, size.x, item.Size.x),
                    GrabIndex(original.rect.yMax - point.y, size.y, item.Size.y));
                sourceItem.SetDragState(true);
            }
            rect.SetAsLastSibling();
            rect.gameObject.SetActive(true);
            Move(pointer.position);
        }

        internal void Rotate(ItemDisplaySnapshot item)
        {
            if (sourceSlot) RotateIcon(item);
            else
            {
                grabbedCell = item.Rotated
                    ? new Vector2Int(item.Size.x - 1 - grabbedCell.y, grabbedCell.x)
                    : new Vector2Int(grabbedCell.y, item.Size.y - 1 - grabbedCell.x);
                copy.ApplyDragAppearance(item, sourceItem.Owner.GetItemPixelSize(item.Size));
            }
            Move(lastPosition);
        }

        private void RotateIcon(ItemDisplaySnapshot item) =>
            rect.localRotation = slotRotation * Quaternion.Euler(0, 0, item.Rotated ? -90f : 0);

        private static int GrabIndex(float offset, float length, int count) =>
            Mathf.Clamp(Mathf.CeilToInt(offset * count / length - .0001f) - 1, 0, count - 1);

        // 拖动期间按视口内的距离加速。即使指针静止，格子滚过它时也要重新判定落点。
        internal void ScrollAtEdge(LoadoutWindowUI screen)
        {
            var scroll = targetScroll;
            if (!Application.isFocused || !scroll || !scroll.gameObject.activeInHierarchy ||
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
            Move(lastPosition);
        }

        // 拖动和库存刷新共用同一命中顺序，遮挡物、滚动区裁切也参与判断。
        internal RaycastResult Hit(Vector2 position)
        {
            var system = EventSystem.current;
            if (!system) return default;
            if (input != system)
            {
                input = system;
                probe = new PointerEventData(input);
            }
            probe.position = position;
            system.RaycastAll(probe, hits);
            var result = hits.Count > 0 ? hits[0] : default;
            hits.Clear();
            return result;
        }

        /// <summary>移动拖动视图，按实际落点上报命中的槽位或网格坐标。</summary>
        internal void Move(Vector2 position)
        {
            if (!movementLayer || !rect) { controller.CancelDrag(); return; }
            lastPosition = position;
            var session = controller.Session;
            controller.Point(position);
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(movementLayer,
                position - grabOffset, movementCamera, out Vector2 local))
                rect.position = movementLayer.TransformPoint(local);
            // 只命中鼠标所在的容器。以原图左上角探测会误选相邻的口袋或装备槽。
            LoadoutSlotUI targetSlot = null;
            ContainerUI targetGrid = null;
            Vector2Int origin = Vector2Int.zero;
            ScrollRect scroll = null;
            var result = Hit(position);
            GameObject hit = result.gameObject;
            if (hit)
            {
                LoadoutSlotUI slot = hit.GetComponentInParent<LoadoutSlotUI>();
                if (slot != null && slot.isActiveAndEnabled && ReferenceEquals(slot.Session, session))
                    targetSlot = slot;
                else
                {
                    CellUI cell = hit.GetComponentInParent<CellUI>();
                    ItemViewUI other = hit.GetComponentInParent<ItemViewUI>();
                    ContainerUI owner = cell != null ? cell.Owner : other != null ? other.Owner : null;
                    Camera camera = result.module != null ? result.module.eventCamera : null;
                    if (owner != null && owner.IsReady && ReferenceEquals(owner.Session, session)
                        && owner.TryResolveCell(position, camera, out origin))
                    {
                        targetGrid = owner;
                        if (sourceItem) origin = Vector2Int.Max(Vector2Int.zero, origin - grabbedCell);
                    }
                }
                scroll = hit.GetComponentInParent<ScrollRect>();
            }
            // 同栏拖动和分区标题、间隙也要保留当前滚动区，避免滚到网格边界就停止。
            SetTargetScroll(scroll && scroll.transform.IsChildOf(controller.transform) ? scroll : null);
            if (targetGrid && sourceItem)
            {
                var targetSize = targetGrid.GetItemPixelSize(controller.DraggedItem.Size);
                if (rect.sizeDelta != targetSize) copy.ApplyDragAppearance(controller.DraggedItem, targetSize);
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

        internal void Hide()
        {
            if (rect) rect.gameObject.SetActive(false);
            if (sourceItem) sourceItem.SetDragState(false);
            if (sourceSlot) sourceSlot.SetDragState(false);
            SetTargetScroll(null);
            if (sourceScroll) sourceScroll.enabled = sourceScrollEnabled;
            sourceScroll = null;
            sourceSlot = null;
            sourceItem = null;
            rect = null;
            movementCamera = null;
        }

        public void Dispose()
        {
            if (copy) UnityEngine.Object.Destroy(copy.gameObject);
            if (icon) UnityEngine.Object.Destroy(icon.gameObject);
        }
    }
}
