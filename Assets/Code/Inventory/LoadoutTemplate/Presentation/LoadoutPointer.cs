using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    // 每个窗口共享一个浮层。物品描述取自值快照，放置结论由拖放控制器提供。
    [DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
    public sealed class LoadoutPointer : MonoBehaviour
    {
        [SerializeField] private TMP_Text caption;
        [SerializeField] private TMP_Text details;
        [SerializeField] private Image accent;
        [SerializeField, Min(1)] private float minWidth = 154;
        [SerializeField, Min(1)] private float maxWidth = 650;
        [SerializeField, Min(1)] private float titleHeight = 44;
        [SerializeField, Min(1)] private float detailsHeight = 34;
        private float expires;
        private bool pinned;
        private Vector2 position;
        private RectTransform canvas;
        private Camera eventCamera;
        private RectTransform Panel => (RectTransform)transform;

        private void Awake()
        {
            canvas = (RectTransform)transform.parent;
            var root = GetComponentInParent<Canvas>().rootCanvas;
            eventCamera = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
        }

        internal void Inspect(Component source, ItemDisplaySnapshot item)
        {
            if (pinned || item == null) return;
            if (source is LoadoutSlotUI slot && slot.Snapshot?.IsGroundBody == true)
            {
                Show(item.Name, string.Empty, LoadoutArt.Amber);
                return;
            }
            string info = $"占格  {item.Size.x} × {item.Size.y}";
            if (item.Capacity > 0) info += $"     弹量  {item.Rounds}/{item.Capacity}";
            else if (item.Count > 1) info += $"     数量  {item.Count}";
            if (item.IsGun) info += item.Chambered ? "    已上膛" : "    空膛";
            Show(item.Name, info, LoadoutArt.Amber);
        }

        // 退出悬停只撤下物品描述，不能盖掉请求等待或失败反馈。
        internal void Leave()
        {
            if (!pinned) Clear();
        }

        internal void Action(string text, Color color, float seconds = 0)
        {
            pinned = true;
            expires = seconds > 0 ? Time.unscaledTime + seconds : 0;
            Show(text, "", color);
        }

        private void Show(string title, string subtitle, Color color)
        {
            var panel = Panel;
            gameObject.SetActive(true);
            caption.text = title;
            details.text = subtitle;
            accent.color = color;
            var width = Mathf.Max(caption.preferredWidth, details.preferredWidth) - caption.rectTransform.sizeDelta.x;
            panel.sizeDelta = new Vector2(Mathf.Clamp(width, minWidth, maxWidth), titleHeight + (subtitle.Length > 0 ? detailsHeight : 0));
            panel.SetAsLastSibling();
        }

        internal void Point(Vector2 value) => position = value;

        // 浮窗和拖动层共用坐标系，大厅内嵌时也以实际显示区域为界。
        private void LateUpdate()
        {
            var panel = Panel;
            if (pinned && expires > 0 && Time.unscaledTime >= expires)
            { Clear(); return; }
            if (!pinned && Mouse.current != null) position = Mouse.current.position.ReadValue();
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, position, eventCamera, out Vector2 pos)) return;
            var area = canvas.rect;
            var size = panel.sizeDelta;
            float x = pos.x - area.xMin, y = area.yMax - pos.y;
            x += x + size.x + 26 > area.width ? -size.x - 18 : 22;
            y += y + size.y + 26 > area.height ? -size.y - 18 : 22;
            panel.anchoredPosition = new Vector2(Mathf.Max(4, x), -Mathf.Max(4, y));
        }

        internal void Clear()
        {
            pinned = false;
            gameObject.SetActive(false);
        }
    }
}
