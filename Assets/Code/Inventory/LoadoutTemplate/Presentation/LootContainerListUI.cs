using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    /// <summary>按快照顺序复用地面、仓库和战利品的容器视图。</summary>
    [DisallowMultipleComponent]
    public sealed class LootContainerListUI : MonoBehaviour
    {
        [SerializeField] private RectTransform content;
        [Tooltip("Content 下现有的首个容器视图；关闭或没有可显示分区时隐藏。")]
        [SerializeField] private ContainerUI firstView;
        [Tooltip("额外分区使用的干净容器预制体资产，不能引用已经绑定数据的场景视图。")]
        [SerializeField] private ContainerUI containerPrefab;
        private readonly List<ContainerUI> pool = new List<ContainerUI>();
        private string currentSource;

        private void Awake() => Clear();

        internal void SetStorageTitle(string title) => firstView.StorageTitle = title;

        internal bool ValidateConfiguration(out string error)
        {
            if (content == null || firstView == null || firstView.transform.parent != content)
            { error = "右栏首个容器必须直接挂在 Content 下。"; return false; }
            if (containerPrefab == null || containerPrefab == firstView || containerPrefab.gameObject.scene.IsValid()
                || containerPrefab.transform.parent != null)
            { error = "右栏缺少根节点挂载 ContainerUI 的容器预制体。"; return false; }
            return firstView.ValidateDisplayConfiguration(out error) && containerPrefab.ValidateDisplayConfiguration(out error);
        }

        internal void Bind(IReadOnlyList<LootSectionSnapshot> sections, LoadoutWindowSession session, LootPage page)
        {
            if (session == null || !session.IsActive || sections == null) { Clear(); return; }
            EnsureFirstView();
            int visibleCount = 0;
            foreach (LootSectionSnapshot section in sections)
            {
                if (section == null || section.Grid == null || !section.Grid.IsReady) continue;
                ContainerUI view = GetView(visibleCount++);
                // 只调整数据视图顺序，尺寸和位置仍交给 Content 的既有自动布局。
                view.transform.SetSiblingIndex(visibleCount - 1);
                view.gameObject.SetActive(true);
                view.BindDisplay(session, section.Grid, section.Body, true);
                if (view == firstView) view.ShowNavigation(page);
            }
            for (int i = visibleCount; i < pool.Count; i++) Hide(pool[i]);
            if (page.Id != currentSource && content.GetComponentInParent<ScrollRect>() is { } scroll)
            {
                scroll.StopMovement();
                scroll.verticalNormalizedPosition = 1f;
            }
            currentSource = page.Id;
        }

        internal void Clear()
        {
            currentSource = null;
            EnsureFirstView();
            foreach (ContainerUI view in pool) Hide(view);
        }

        private void EnsureFirstView()
        {
            if (pool.Count == 0 && firstView != null) pool.Add(firstView);
        }

        private ContainerUI GetView(int index)
        {
            if (index == pool.Count) pool.Add(Instantiate(containerPrefab, content, false));
            else if (pool[index] == null) pool[index] = Instantiate(containerPrefab, content, false);
            return pool[index];
        }

        private static void Hide(ContainerUI view)
        {
            if (view == null) return;
            view.Disconnect();
            view.gameObject.SetActive(false);
        }

        private void OnDisable() => Clear();
    }
}
