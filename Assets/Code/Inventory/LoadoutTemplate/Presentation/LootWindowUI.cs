using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    [Serializable]
    public sealed class LootViewBinding
    {
        public LootSectionKind kind;
        public ContainerUI view;
    }
    /// <summary>只接线用户制作的通用网格/容器视图，不生成固定界面层级。</summary>
    [DisallowMultipleComponent]
    public sealed class LootWindowUI : MonoBehaviour
    {
        [SerializeField] private LoadoutWindowUI window;
        [SerializeField] private LoadoutTemplateUI playerBindings;
        [SerializeField] private LootContainerListUI containerList;
        [SerializeField] private LootViewBinding[] views = Array.Empty<LootViewBinding>();
        public bool ValidateConfiguration(out string error)
        {
            error = null;
            if (window == null || playerBindings == null) { error = "战利品 UI 缺少窗口或玩家绑定引用。"; return false; }
            if (containerList != null) return containerList.ValidateConfiguration(out error);
            if (views == null || views.Length == 0) { error = "战利品 UI 尚未接线用户制作的通用网格分区。"; return false; }
            var unique = new HashSet<LootSectionKind>();
            var uniqueViews = new HashSet<ContainerUI>();
            foreach (LootViewBinding binding in views)
            {
                if (binding == null || binding.view == null || !unique.Add(binding.kind) || !uniqueViews.Add(binding.view))
                { error = "战利品 UI 分区视图为空、类别重复或多个分区共用了同一视图。"; return false; }
                if (!binding.view.ValidateDisplayConfiguration(out error)) return false;
            }
            return true;
        }
        internal bool ValidateSections(IReadOnlyList<LootSectionSnapshot> sections, out string error)
        {
            if (!ValidateConfiguration(out error)) return false;
            if (containerList != null) return containerList.ValidateSections(sections, out error);
            foreach (LootSectionSnapshot section in sections)
            {
                if (!section.Grid.IsReady) continue;
                LootViewBinding found = null;
                foreach (LootViewBinding binding in views) if (binding.kind == section.Kind) { found = binding; break; }
                if (found == null) { error = "战利品 UI 未接线分区：" + section.Kind; return false; }
                if (section.Body != null && section.Body.Items.Count != 0 && found.view.Slot == null)
                { error = "战利品 UI 未接线容器本体拖拽槽：" + section.Kind; return false; }
            }
            return true;
        }
        // 按分区顺序将只读物资数据交给已配置的容器视图。
        internal void Bind(IReadOnlyList<LootSectionSnapshot> sections, LoadoutWindowSession session)
        {
            if (containerList != null) { containerList.Bind(sections, session); return; }
            foreach (LootViewBinding binding in views ?? Array.Empty<LootViewBinding>())
            {
                if (binding?.view == null) continue;
                LootSectionSnapshot found = null;
                foreach (LootSectionSnapshot section in sections) if (section.Kind == binding.kind) { found = section; break; }
                binding.view.gameObject.SetActive(found != null && found.Grid.IsReady);
                if (found != null) binding.view.BindDisplay(session, found.Grid, found.Body, true);
                else binding.view.Disconnect();
            }
        }
        // 清空所有拾取面板的显示；权限和会话由角色端维护。
        internal void Clear()
        {
            if (containerList != null) containerList.Clear();
            else foreach (LootViewBinding binding in views) binding?.view?.Disconnect();
        }
        // 面板销毁或停用时撤销本地显示。
        private void OnDisable() => Clear();
    }
}
