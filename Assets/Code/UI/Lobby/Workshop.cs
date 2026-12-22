using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using SDC.Events;
using static WorkshopEvents;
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
    private readonly object address;
    private readonly WorkshopEquipment equipment;
    private readonly EventSubscription weaponState, modelState, errors;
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
        var mount = Rect(ui.Page, "整备窗口", 960, 540, 0, 0);
        mount.localScale = Vector3.one * .94f;
        mount.gameObject.SetActive(false);
        view = Object.Instantiate(ui.Art.inventory, mount, false);
        address = view.gameObject;
        view.ConfigureLobby();
        drag = view.GetComponent<LoadoutDragController>();
        foreach (var scroll in view.GetComponentsInChildren<ScrollRect>(true)) scroll.scrollSensitivity = 45f;

        ui.Heading("角色整备", "LOADOUT");
        ui.Label(ui.Page, "随身容器", 775, 48, 360, 60, 30, White, TextAlignmentOptions.Center);

        string proceed = online ? "返回房间" : "开始单机";
        ui.Prompt(proceed, confirm, back);
        ui.Label(ui.Page, "Ctrl + 左键 存取    R 旋转    ·    战局内消耗与拾取不写回仓库",
            840, 1008, 890, 48, 23, Muted, TextAlignmentOptions.Right);
        Fill(ui.Page, "角色与武器", 134, 117, 286, 845, Ink);
        ui.Label(ui.Page, profile.Name, 152, 130, 250, 52, 26, Gold, TextAlignmentOptions.Center);
        model = ui.Label(ui.Page, ui.Art.ModelName(profile.Model), 195, 193, 164, 50, 24, White, TextAlignmentOptions.Center);
        ui.Button(ui.Page, "‹", 150, 195, 45, () => ChangeModel(-1), false, 46);
        ui.Button(ui.Page, "›", 360, 195, 45, () => ChangeModel(1), false, 46);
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
                () => EventBus.Global.Publish(SelectWeapon, address, slot), false, 40, 21);
        }
        weaponName = ui.Label(controls, "", 0, 109, 250, 52, 29, White);
        durability = ui.Label(controls, "", 0, 166, 252, 36, 21, Muted);
        magazine = ui.Label(controls, "", 0, 203, 252, 36, 21);
        chamber = ui.Label(controls, "", 0, 241, 111, 36, 21, Gold);
        chamberButton = ui.Button(controls, "上膛", 128, 241, 121,
            () => EventBus.Global.Publish(ChamberRound, address), false, 37, 20);

        // 整备事件同步送达，先接收初始显示和操作反馈再建立本页控制器。
        var bus = EventBus.Global;
        try
        {
            weaponState = bus.Subscribe<Weapon>(WeaponChanged, address, view, RefreshWeapon);
            modelState = bus.Subscribe<byte>(ModelChanged, address, view, value => model.text = ui.Art.ModelName(value));
            errors = bus.Subscribe<string>(Failed, address, view, ui.Notify);
            equipment = new WorkshopEquipment(profile, address);
            mount.gameObject.SetActive(true);
            ChangePage(0);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void ChangePage(int step)
    {
        if (drag.IsDragging || drag.IsWaiting) return;
        page = (page + step + LoadoutKit.PageCount) % LoadoutKit.PageCount;
        EventBus.Global.Publish(SelectPage, address, page);
        pageLabel.text = $"{page + 1}  /  {LoadoutKit.PageCount}";
    }

    private void ChangeModel(int direction) => EventBus.Global.Publish(SwitchModel, address, direction);

    // 仅依据控制器投影刷新界面，空手和近战状态不显示枪械操作。
    private void RefreshWeapon(Weapon weapon)
    {
        for (int i = 0; i < selectors.Length; i++)
            selectors[i].SetPrimary(WeaponSlots[i] == weapon.Slot);
        view.GetComponent<LoadoutTemplateUI>().SetHeld(weapon.IsGun ? weapon.Slot : null);
        weaponName.text = weapon.Name ?? "空手";
        durability.text = weapon.IsGun ? $"耐久   {weapon.Durability:0}   /   {weapon.MaxDurability:0}" : "";
        magazine.text = !weapon.IsGun ? "" : weapon.Capacity == 0 ? "未装弹匣" : $"弹匣   {weapon.Rounds}   /   {weapon.Capacity}";
        chamber.text = !weapon.IsGun ? "" : weapon.Chambered ? "已上膛" : "空膛";
        chamberButton.gameObject.SetActive(!weapon.Chambered && weapon.Rounds > 0);
        RefreshActions(weapon.Parts);
    }

    // 镜座等配件会增减子槽，复用已有按钮并同步换绑标题和目标。
    private void RefreshActions(IReadOnlyList<Part> parts)
    {
        int row = 0;
        if (parts != null)
        {
            foreach (var part in parts)
            {
                string title = part.Slot switch
                {
                    ItemAssemblySlots.Magazine => "弹匣",
                    ItemAssemblySlots.Muzzle => "枪口",
                    ItemAssemblySlots.Rail => "镜座",
                    ItemAssemblySlots.Optic => "瞄具",
                    _ => part.Name
                };
                Bind((part.Installed.IsValid ? "卸下" : "安装") + title,
                    () => EventBus.Global.Publish(ExchangePart, address, part));
            }
            Bind("补满随身弹匣", () => EventBus.Global.Publish(FillMagazine, address));
        }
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

    internal bool Tick()
    {
        equipment.Refresh();
        return drag.IsDragging || drag.IsWaiting || drag.CancelledThisFrame;
    }

    public void Dispose()
    {
        weaponState.Dispose();
        modelState.Dispose();
        errors.Dispose();
        equipment?.Dispose();
        if (view) view.gameObject.SetActive(false);
    }
}
