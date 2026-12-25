using System;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[Serializable]
internal sealed class GunsmithStats
{
    [SerializeField] private TMP_Text durability, magazine, chamber, damage, range, interval, spread, recoil, size, mode, rate, ammo;
    [SerializeField] private Image durabilityBar, magazineBar;
    [SerializeField] private GameObject panel;
    [SerializeField] private GunsmithButton expand, collapse;
    private ItemManifestCatalog catalog;
    private ItemDisplayData original;
    private WeaponCombatParameters baseline;
    private BackpackTag ammoType;

    internal void Bind(ItemManifestCatalog items, ItemDisplayData gun)
    {
        expand.Click = () => Toggle(true);
        collapse.Click = () => Toggle(false);
        catalog = items;
        original = gun;
        var state = gun.RuntimeItem.WeaponState;

        // 两边固定用同一种参考弹算差值，换空匣不应让伤害变成零。
        ammoType = state.ChamberAmmo;
        var mag = state.Magazine?.MagazineState;
        if (ammoType.IsEmpty && mag?.RoundCount > 0) ammoType = mag.Rounds[0];
        if (ammoType.IsEmpty)
            foreach (var item in items.Manifests)
                if (item && item.GetFragment<AmmoDefinitionFragment>() is { } bullet &&
                    bullet.AmmoType.MatchesTagExact(state.Definition.AmmoType))
                {
                    ammoType = item.ItemType;
                    break;
                }
        ammo.text = items.TryGet(ammoType, out var reference) ? reference.name : "无";
        WeaponParameterCalculator.TryCalculate(gun.RuntimeItem, catalog, ammoType, out baseline);
    }

    private void Toggle(bool value)
    {
        panel.SetActive(value);
        expand.gameObject.SetActive(!value);
    }

    internal void Show(ItemDisplayData display)
    {
        var gun = display.RuntimeItem;
        var state = gun.WeaponState;
        var def = state.Definition;
        var mag = state.Magazine?.MagazineState;
        durability.text = $"{state.Durability:0.#} / {def.MaxDurability:0.#}";
        durabilityBar.fillAmount = def.MaxDurability > 0 ? state.Durability / def.MaxDurability : 0;
        magazine.text = mag == null ? "未安装" : $"{mag.RoundCount} / {mag.Capacity}";
        magazineBar.fillAmount = mag == null ? 0 : (float)mag.RoundCount / mag.Capacity;
        chamber.text = state.ChamberAmmo.IsEmpty ? "空膛" : "已上膛";
        range.text = $"{def.Range:0.#} m";
        mode.text = def.FireMode == WeaponFireMode.Automatic ? "全自动" : "半自动";
        var a = original.OriginalSize;
        var b = display.OriginalSize;
        size.text = a == b ? $"{a.x} × {a.y}" : $"{a.x} × {a.y}  →  {b.x} × {b.y}";
        if (baseline.Interval <= 0 || !WeaponParameterCalculator.TryCalculate(gun, catalog, ammoType, out var value))
        {
            damage.text = interval.text = rate.text = spread.text = recoil.text = "—";
            return;
        }
        damage.text = Change(baseline.Damage, value.Damage);
        interval.text = Change(baseline.Interval, value.Interval, " s");
        rate.text = Change(60f / baseline.Interval, 60f / value.Interval, " 发/分");
        spread.text = Change(baseline.Spread, value.Spread, "°");
        recoil.text = Change(baseline.Recoil * def.RecoilPitch, value.Recoil * def.RecoilPitch, "°");
    }

    private static string Change(float before, float after, string unit = "") =>
        Mathf.Approximately(before, after) ? $"{after:0.###}{unit}" : $"{before:0.###} → {after:0.###}{unit}";
}
