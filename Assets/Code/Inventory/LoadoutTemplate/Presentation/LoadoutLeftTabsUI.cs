using TMPro;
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
        [SerializeField] private TMP_Text equipmentLabel, healthLabel;
        [SerializeField] private Color activeTab, idleTab;
        [SerializeField] private Color activeMark, idleMark;
        [SerializeField] private Color activeLabel, idleLabel;
        [SerializeField] private LoadoutDragController dragController;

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
            // 健康页仍可存取容器，但不把物品自动装备到隐藏的六个槽位。
            dragController.AllowEquipment = !showHealth;
            equipmentPage.SetActive(!showHealth);
            healthPage.SetActive(showHealth);
            Style(equipmentTab, equipmentMark, equipmentLabel, !showHealth);
            Style(healthTab, healthMark, healthLabel, showHealth);
        }

        private void Style(Button tab, Image mark, TMP_Text label, bool selected)
        {
            mark.color = selected ? activeMark : idleMark;
            tab.image.color = selected ? activeTab : idleTab;
            label.color = selected ? activeLabel : idleLabel;
        }
    }
}
