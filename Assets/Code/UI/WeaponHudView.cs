using System;
using RPG4.LoadoutTemplate;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 只更新预制体内已排版好的武器图标、文本、槽位刻度及进度线。
[DisallowMultipleComponent]
public sealed class WeaponHudView : MonoBehaviour
{
    // 为指定库存显示定义配置独立 HUD 剪影，其余物品沿用库存图标。
    [Serializable]
    private struct WeaponIconOverride
    {
        public LoadoutItemDefinition definition;
        public Sprite sprite;
    }

    [SerializeField] private Image weaponIcon;
    [SerializeField] private WeaponIconOverride[] weaponIcons;
    [SerializeField] private GameObject slotStrip;
    [SerializeField] private Image primaryOne, primaryTwo, secondary, melee;
    [SerializeField] private TMP_Text magazineRounds, magazineCount;
    [SerializeField] private GameObject chamberPlusOne, emptyChamberIcon;
    [SerializeField] private Image reloadFill;
    [SerializeField, Min(0)] private int lowAmmoThreshold = 3;
    [SerializeField] private Color normalAmmoColor = Color.white;
    [SerializeField] private Color lowAmmoColor = new Color(1f, .28f, .26f);
    [SerializeField] private Color selectedSlotColor = Color.white;
    [SerializeField] private Color inactiveSlotColor = new Color(1f, 1f, 1f, .35f);
    private int shownSpare = -1;

    // 仅切换显示层，根节点的本机驱动可以持续同步。
    internal void SetVisible(bool visible) => gameObject.SetActive(visible);

    // 按已确认的装备更新剪影和兼容备用匣数量。
    internal void SetWeapon(InventoryEntry item, int spare)
    {
        Sprite sprite = item.Definition.Icon;
        foreach (var entry in weaponIcons)
        {
            if (!entry.definition || !entry.sprite || entry.definition.DefinitionId != item.DefinitionId) continue;
            sprite = entry.sprite;
            break;
        }
        weaponIcon.sprite = sprite;
        weaponIcon.enabled = sprite;
        if (shownSpare != spare)
        {
            magazineCount.text = spare.ToString();
            shownSpare = spare;
        }
    }

    internal void SetAmmo(int rounds, bool chamberLoaded)
    {
        magazineRounds.text = rounds.ToString("D2");
        magazineRounds.color = rounds <= lowAmmoThreshold ? lowAmmoColor : normalAmmoColor;
        chamberPlusOne.SetActive(rounds == 0 && chamberLoaded);
        emptyChamberIcon.SetActive(!chamberLoaded);
    }

    // 将已存在的横向填充层对齐当前枪械动作的实际进度。
    internal void SetReload(bool active, float progress)
    {
        reloadFill.enabled = active;
        if (active) reloadFill.fillAmount = progress;
    }

    // 在提示期间高亮实际握持槽，刻度的位置完全由预制体保存。
    internal void SetSlotStrip(bool visible, LoadoutSlotId slot)
    {
        slotStrip.SetActive(visible);
        if (!visible) return;
        primaryOne.color = slot == LoadoutSlotId.PrimaryWeapon1 ? selectedSlotColor : inactiveSlotColor;
        primaryTwo.color = slot == LoadoutSlotId.PrimaryWeapon2 ? selectedSlotColor : inactiveSlotColor;
        secondary.color = slot == LoadoutSlotId.SecondaryWeapon ? selectedSlotColor : inactiveSlotColor;
        melee.color = slot == LoadoutSlotId.MeleeWeapon ? selectedSlotColor : inactiveSlotColor;
    }
}
