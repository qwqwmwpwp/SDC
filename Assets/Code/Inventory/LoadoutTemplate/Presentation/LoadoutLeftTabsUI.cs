using UnityEngine;
using UnityEngine.UI;

namespace RPG4.LoadoutTemplate
{
    // 管理本地背包左栏的装备、健康页签和选中样式。
    [DisallowMultipleComponent]
    public sealed class LoadoutLeftTabsUI : MonoBehaviour
    {
        [SerializeField] private GameObject equipmentPage;
        [SerializeField] private GameObject healthPage;
        [SerializeField] private Button equipmentTab;
        [SerializeField] private Button healthTab;
        [SerializeField] private Image equipmentMark, healthMark;
        [SerializeField] private Color activeTab = new Color32(38, 72, 68, 224);
        [SerializeField] private Color idleTab = new Color32(13, 22, 26, 184);
        [SerializeField] private LoadoutDragController dragController;

        internal void EquipmentOnly()
        {
            equipmentTab.transform.parent.gameObject.SetActive(false);
            Display(false);
        }

        // 每次开窗从装备页开始，接收本窗口的页签点击。
        private void OnEnable()
        {
            equipmentTab.onClick.AddListener(ShowEquipment);
            healthTab.onClick.AddListener(ShowHealth);
            Display(false);
        }

        // 关闭窗口时解除点击监听。
        private void OnDisable()
        {
            equipmentTab.onClick.RemoveListener(ShowEquipment);
            healthTab.onClick.RemoveListener(ShowHealth);
        }

        // 显示角色装备并恢复六个槽位的交互。
        private void ShowEquipment() => SelectPage(false);

        // 显示角色健康页并保留当前背包会话。
        private void ShowHealth() => SelectPage(true);

        // 切换内容前撤销仍在预览的拖动，恢复物品外观和落点。
        private void SelectPage(bool showHealth)
        {
            if (healthPage.activeSelf == showHealth) return;
            if (dragController.IsDragging) dragController.CancelDrag();
            Display(showHealth);
        }

        // 同步两个内容根的显隐和对应按钮的底图。
        private void Display(bool showHealth)
        {
            equipmentPage.SetActive(!showHealth);
            healthPage.SetActive(showHealth);
            Style(equipmentTab, !showHealth, equipmentMark);
            Style(healthTab, showHealth, healthMark);
        }

        private void Style(Button tab, bool selected, Image mark)
        {
            mark.color = selected ? LoadoutArt.Mint : LoadoutArt.Line;
            tab.image.color = selected ? activeTab : idleTab;
            tab.GetComponentInChildren<TMPro.TMP_Text>(true).color = selected ? Color.white : LoadoutArt.Muted;
        }
    }
}
