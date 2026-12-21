using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static LobbyCanvas;
using Object = UnityEngine.Object;

// 角色大厅复用战斗背包的三栏预制体。右栏只订阅当前仓库页，不建立地面拾取会话。
internal sealed class Workshop : IDisposable
{
    private static readonly LoadoutSlotId[] WeaponSlots =
        { LoadoutSlotId.PrimaryWeapon1, LoadoutSlotId.PrimaryWeapon2, LoadoutSlotId.SecondaryWeapon };
    private readonly LobbyCanvas ui;
    private readonly LocalProfile profile;
    private RoleLoadoutController Role => profile.Role;
    private readonly LocalLoadoutWindow window;
    private readonly LoadoutWindowUI view;
    private readonly LoadoutDragController drag;
    private readonly TMP_Text model, pageLabel, weaponName, durability, magazine, chamber;
    private readonly RectTransform controls;
    private readonly LobbyButton[] selectors = new LobbyButton[WeaponSlots.Length];
    private readonly LobbyButton chamberButton;
    private readonly List<LobbyButton> actions = new();
    private int page;

    internal Workshop(LobbyCanvas ui, LocalProfile profile, bool online, Action confirm, Action back)
    {
        this.ui = ui;
        this.profile = profile;
        var mount = Rect(ui.Page, "整备窗口", 960, 540, 0, 0);
        mount.localScale = Vector3.one * .94f;
        mount.gameObject.SetActive(false);
        view = Object.Instantiate(ui.Art.inventory, mount, false);
        view.ConfigureLobby();
        drag = view.GetComponent<LoadoutDragController>();
        AddSlotLabels();
        foreach (var scroll in view.GetComponentsInChildren<ScrollRect>(true)) scroll.scrollSensitivity = 45f;

        ui.Heading("角色整备", "LOADOUT");
        ui.Label(ui.Page, "随身容器", 775, 48, 360, 60, 30, White, TextAlignmentOptions.Center);
        ui.Label(ui.Page, "本地仓库", 1262, 48, 226, 60, 30, White, TextAlignmentOptions.Center);
        string proceed = online ? "返回房间" : "开始单机";
        ui.Prompt(proceed, confirm, back);
        ui.Label(ui.Page, "拖动放置    R 旋转    ·    战局内消耗与拾取不写回仓库",
            840, 1008, 890, 48, 23, Muted, TextAlignmentOptions.Right);
        Fill(ui.Page, "角色与武器", 134, 117, 286, 845, Ink);
        ui.Label(ui.Page, profile.Name, 152, 130, 250, 52, 26, Gold, TextAlignmentOptions.Center);
        model = ui.Label(ui.Page, MatchPanel.ModelName(profile.Model), 195, 193, 164, 50, 24, White, TextAlignmentOptions.Center);
        ui.Button(ui.Page, "‹", 150, 195, 45, ChangeModel, false, 46);
        ui.Button(ui.Page, "›", 360, 195, 45, ChangeModel, false, 46);
        pageLabel = ui.Label(ui.Page, "", 1430, 963, 145, 38, 22, White, TextAlignmentOptions.Center);
        ui.Button(ui.Page, "上一页", 1332, 963, 96, () => ChangePage(-1), false, 36, 20);
        ui.Button(ui.Page, "下一页", 1575, 963, 96, () => ChangePage(1), false, 36, 20);
        ui.Button(ui.Page, proceed, 153, 880, 248, confirm, true);
        ui.Label(ui.Page, "先将配件或弹药拖入随身容器", 150, 814, 257, 48, 18, Muted, TextAlignmentOptions.Center);

        controls = Rect(ui.Page, "持枪整备", 151, 268, 252, 540);
        Fill(controls, "分隔线", 0, 0, 252, 1, Line);
        ui.Label(controls, "出战手持", 0, 12, 246, 40, 22, Muted);
        for (int i = 0; i < WeaponSlots.Length; i++)
        {
            var slot = WeaponSlots[i];
            selectors[i] = ui.Button(controls, i == 2 ? "副枪" : "主 " + (i + 1), 86 * i, 58, 80,
                () => Select(slot), false, 40, 21);
        }
        weaponName = ui.Label(controls, "", 0, 109, 250, 52, 29, White);
        durability = ui.Label(controls, "", 0, 166, 252, 36, 21, Muted);
        magazine = ui.Label(controls, "", 0, 203, 252, 36, 21);
        chamber = ui.Label(controls, "", 0, 241, 111, 36, 21, Gold);
        chamberButton = ui.Button(controls, "上膛", 128, 241, 121, Chamber, false, 37, 20);
        RefreshWeapon();

        window = new LocalLoadoutWindow(Role, view.gameObject);
        window.Connect();
        mount.gameObject.SetActive(true);
        ChangePage(0);
        Role.Committed += RefreshWeapon;
    }

    private void AddSlotLabels()
    {
        foreach (var binding in view.GetComponent<LoadoutTemplateUI>().EquipmentSlots)
        {
            string caption = binding.slotId switch
            {
                LoadoutEquipmentSlotId.Helmet => "头盔",
                LoadoutEquipmentSlotId.BodyArmor => "护甲",
                LoadoutEquipmentSlotId.SecondaryWeapon => "副武器",
                LoadoutEquipmentSlotId.MeleeWeapon => "近战",
                LoadoutEquipmentSlotId.PrimaryWeapon1 => "主武器 1",
                _ => "主武器 2"
            };
            var slot = binding.view.RectTransform;
            var basePlate = Fill(slot, "装备底色", 0, 0, slot.rect.width, slot.rect.height, new Color32(31, 48, 71, 204));
            basePlate.transform.SetAsFirstSibling();
            var plate = Fill(slot, "槽位", 0, 0, slot.rect.width, 29, Ink);
            ui.Label(plate.transform, caption, 7, 0, slot.rect.width - 10, 29, 17, White);
        }
    }

    private void ChangePage(int step)
    {
        if (drag.IsDragging || drag.IsWaiting) return;
        page = (page + step + profile.Pages.Length) % profile.Pages.Length;
        window.OpenWarehouse(profile.Pages[page]);
        pageLabel.text = $"{page + 1}  /  {profile.Pages.Length}";
    }

    private void ChangeModel()
    {
        profile.SelectModel((byte)(1 - profile.Model));
        model.text = MatchPanel.ModelName(profile.Model);
    }

    private void Select(LoadoutSlotId slot)
    {
        if (!Role.TrySelectWeapon(slot, out string reason)) ui.Notify(reason);
    }

    private void Chamber()
    {
        if (Role.TryGetCurrentWeapon(out var gun, out _) && !Role.TryChamberRound(gun.ItemId, out string reason))
            ui.Notify(reason);
    }

    // 仅手持相关提交更新左栏，按实际回退槽显示选中状态。
    private void RefreshWeapon(LoadoutCommitRecord commit = null)
    {
        if (commit != null && !Role.AffectsEquippedWeapon(commit)) return;
        var entry = Role.CurrentWeaponEntry(out var slot);
        for (int i = 0; i < selectors.Length; i++)
            selectors[i].SetPrimary(entry != null && WeaponSlots[i] == slot);
        weaponName.text = entry?.Name ?? "空手";
        var gun = entry?.RuntimeItem;
        var state = gun?.WeaponState;
        var mag = state?.Magazine?.MagazineState;
        durability.text = state == null ? "" : $"耐久   {state.Durability:0}   /   {state.Definition.MaxDurability:0}";
        magazine.text = state == null ? "" : mag == null ? "未装弹匣" : $"弹匣   {mag.RoundCount}   /   {mag.Capacity}";
        chamber.text = state == null ? "" : state.ChamberAmmo.IsEmpty ? "空膛" : "已上膛";
        chamberButton.gameObject.SetActive(state?.ChamberAmmo.IsEmpty == true && mag?.RoundCount > 0);
        RefreshActions(state == null ? null : gun);
    }

    // 镜座等配件会增减子槽。按行复用按钮，标题与目标同时换绑，隐藏行释放旧物品。
    private void RefreshActions(RuntimeItem gun)
    {
        int row = 0;
        foreach (var node in ItemAssemblyTraversal.Enumerate(gun))
            foreach (var part in node.Assembly.Slots)
            {
                string id = part.SlotId;
                string title = id switch
                {
                    ItemAssemblySlots.Magazine => "弹匣",
                    ItemAssemblySlots.Muzzle => "枪口",
                    ItemAssemblySlots.Rail => "镜座",
                    ItemAssemblySlots.Optic => "瞄具",
                    _ => part.DisplayName
                };
                bool installed = node.Assembly.GetChild(id) != null;
                Bind((installed ? "卸下" : "安装") + title, () => Exchange(node, id, installed));
            }
        if (gun != null) Bind("补满随身弹匣", LoadMagazine);
        for (; row < actions.Count; row++)
        {
            actions[row].Click = null;
            actions[row].gameObject.SetActive(false);
        }

        void Bind(string text, Action click)
        {
            if (row == actions.Count)
                actions.Add(ui.Button(controls, text, 0, 295 + 46 * row, 248, click, false, 39, 21));
            else
            {
                var button = actions[row];
                button.SetText(text);
                button.Click = click;
                button.gameObject.SetActive(true);
            }
            row++;
        }
    }

    private void Exchange(RuntimeItem parent, string slot, bool remove)
    {
        ItemId other = ItemId.None;
        if (!remove)
        {
            foreach (var item in Role.EnumerateOwnedRootItems())
                if (parent.Assembly.CanAccept(slot, item, Role.ManifestCatalog)) { other = item.ItemId; break; }
            if (!other.IsValid) { ui.Notify("随身容器中没有兼容的物品"); return; }
        }
        if (!Role.TryExchangeAssembly(parent.ItemId, slot, other, out string error)) ui.Notify(error);
    }

    private void LoadMagazine()
    {
        string error = null;
        foreach (var mag in Role.EnumerateOwnedRootItems())
        {
            if (mag.MagazineState == null) continue;
            int free = mag.MagazineState.Capacity - mag.MagazineState.RoundCount;
            if (free <= 0) continue;
            foreach (var ammo in Role.EnumerateOwnedRootItems())
            {
                var type = ammo.GetFragment<AmmoDefinitionFragment>();
                if (type == null || !type.AmmoType.MatchesTagExact(mag.MagazineState.Definition.AmmoType)) continue;
                if (Role.TryLoadMagazine(mag.ItemId, ammo.ItemId, Math.Min(free, ammo.StackCount), out error)) return;
            }
        }
        ui.Notify(error ?? "请携带未满的独立弹匣和兼容的散装子弹");
    }

    internal bool Tick()
    {
        window.Refresh();
        return drag.IsDragging || drag.IsWaiting || drag.CancelledThisFrame;
    }

    public void Dispose()
    {
        if (Role) Role.Committed -= RefreshWeapon;
        window.Dispose();
        if (view) view.gameObject.SetActive(false);
        profile.Flush();
    }
}
