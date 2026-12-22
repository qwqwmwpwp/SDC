using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    // 整框或一组格线共用一个图形，随 Mask 裁切，不参与落点射线。
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class LoadoutFrame : MaskableGraphic
    {
        [SerializeField, Min(.5f)] private float width = 1.5f;
        [SerializeField] private bool dashed;
        private IReadOnlyList<Rect> segments;
        private Color? baseTint;

        // 高亮结束后恢复预制体的描边色，装备槽和物品可分别调色。
        internal void Highlight(Color? tint)
        {
            baseTint ??= color;
            color = tint ?? baseTint.Value;
        }
#if UNITY_EDITOR
        [Tooltip("仅在编辑器展示网格占位，实际格子始终取自库存。")]
        [SerializeField] private Vector2Int previewGrid;
#endif

        // 格线以左上角为原点，列表由容器复用，同尺寸换形状也要刷新。
        internal void SetSegments(IReadOnlyList<Rect> value)
        {
            segments = value;
            SetVerticesDirty();
        }

        internal static LoadoutFrame AddDashed(Transform parent, Color tint)
        {
            var line = LoadoutArt.Child<LoadoutFrame>(parent, "来源虚线");
            line.width = 2f;
            line.color = tint;
            line.dashed = true;
            return line;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r = rectTransform.rect;
            if (segments != null)
            {
                for (int i = 0; i < segments.Count; i++)
                {
                    var edge = segments[i];
                    Edge(r.xMin + edge.xMin, r.yMax + edge.yMin, r.xMin + edge.xMax, r.yMax + edge.yMax);
                }
                return;
            }
            if (r.width <= width * 2 || r.height <= width * 2) return;
#if UNITY_EDITOR
            if (!Application.isPlaying && previewGrid.x > 0 && previewGrid.y > 0)
            {
                for (int i = 1; i < Mathf.Min(previewGrid.x, 64); i++)
                {
                    float x = r.xMin + r.width * i / previewGrid.x;
                    Edge(x - width / 2, r.yMin, x + width / 2, r.yMax);
                }
                for (int i = 1; i < Mathf.Min(previewGrid.y, 128); i++)
                {
                    float y = r.yMin + r.height * i / previewGrid.y;
                    Edge(r.xMin, y - width / 2, r.xMax, y + width / 2);
                }
            }
#endif
            if (dashed)
            {
                // 两端保留等长的角标，旋转或换格距时仍四角闭合。
                int columns = Mathf.Max(1, Mathf.RoundToInt(r.width / 13f));
                int rows = Mathf.Max(1, Mathf.RoundToInt(r.height / 13f));
                for (int i = 0; i <= columns; i++)
                {
                    float x = r.xMin + r.width * i / columns;
                    float left = Mathf.Max(r.xMin, x - 4f), right = Mathf.Min(r.xMax, x + 4f);
                    Edge(left, r.yMin, right, r.yMin + width);
                    Edge(left, r.yMax - width, right, r.yMax);
                }
                for (int i = 0; i <= rows; i++)
                {
                    float y = r.yMin + r.height * i / rows;
                    float bottom = Mathf.Max(r.yMin + width, y - 4f), top = Mathf.Min(r.yMax - width, y + 4f);
                    Edge(r.xMin, bottom, r.xMin + width, top);
                    Edge(r.xMax - width, bottom, r.xMax, top);
                }
                return;
            }
            Edge(r.xMin, r.yMin, r.xMax, r.yMin + width);
            Edge(r.xMin, r.yMax - width, r.xMax, r.yMax);
            Edge(r.xMin, r.yMin + width, r.xMin + width, r.yMax - width);
            Edge(r.xMax - width, r.yMin + width, r.xMax, r.yMax - width);

            void Edge(float left, float bottom, float right, float top)
            {
                int i = vh.currentVertCount;
                vh.AddVert(new Vector2(left, bottom), color, Vector2.zero);
                vh.AddVert(new Vector2(left, top), color, Vector2.zero);
                vh.AddVert(new Vector2(right, top), color, Vector2.zero);
                vh.AddVert(new Vector2(right, bottom), color, Vector2.zero);
                vh.AddTriangle(i, i + 1, i + 2);
                vh.AddTriangle(i, i + 2, i + 3);
            }
        }
    }

    internal static class LoadoutArt
    {
        internal static readonly Color Line = new Color32(143, 168, 188, 105);
        internal static readonly Color Mint = new Color32(106, 243, 193, 255);
        internal static readonly Color Amber = new Color32(255, 184, 84, 255);
        internal static readonly Color Red = new Color32(255, 115, 100, 255);
        internal static readonly Color Muted = new Color32(176, 197, 207, 255);

        internal static T Child<T>(Transform parent, string name) where T : Graphic
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(T));
            go.layer = parent.gameObject.layer;
            var graphic = go.GetComponent<T>();
            var r = graphic.rectTransform;
            r.SetParent(parent, false);
            r.anchorMin = r.anchoredPosition = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.sizeDelta = Vector2.zero;
            graphic.raycastTarget = false;
            return graphic;
        }

        internal static string Amount(ItemDisplaySnapshot item)
        {
            if (item == null) return "";
            if (item.IsGun) return item.Capacity > 0 ? $"{item.Rounds}/{item.Capacity}" : "无弹匣";
            if (item.Capacity > 0) return item.Rounds.ToString();
            return item.Count > 1 ? item.Count.ToString() : "";
        }
    }
}
