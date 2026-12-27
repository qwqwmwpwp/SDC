using System;
using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using SDC.Events;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 复用整备页内嵌的三栏背包。窗口地址固定，每次进入重新建立本地仓库会话。
internal sealed class Workshop : MonoBehaviour
{
    private static readonly LoadoutSlotId[] WeaponSlots =
        { LoadoutSlotId.PrimaryWeapon1, LoadoutSlotId.PrimaryWeapon2, LoadoutSlotId.SecondaryWeapon };

    [SerializeField] private LoadoutWindowUI view;
    [SerializeField] private TMP_Text nickname, model, pageLabel, prompt, storageTitle;
    [SerializeField] private LobbyButton previousModel, nextModel, previousPage, nextPage;
    [SerializeField] private LobbyButton proceed, confirmButton, backButton;

    [Header("持枪整备")]
    [Tooltip("依次为主武器 1、主武器 2、副武器。")]
    [SerializeField] private LobbyButton[] selectors;
    [SerializeField] private TMP_Text weaponName, durability, magazine, chamber;
    [SerializeField] private LobbyButton chamberButton, fillButton;
    [SerializeField] private LobbyButton buildButton;
    [SerializeField] private GunsmithView gunsmithPrefab;

    private WorkshopEquipment equipment;
    private LobbyCanvas lobby;
    private EventSubscription inspect;
    private GunsmithView gunsmith;
    private string heldGun;
    private int closedFrame = -1;
    private LoadoutDragController drag;
    private readonly List<(RectTransform content, Vector2 origin)> scrollStarts = new();
    private int page;

    private void Awake()
    {
        if (!view || !storageTitle) return;
        // 在首次快照改写右栏之前，使用预制体上的仓库标题配置固定窗口地址。
        view.ConfigureLobby(storageTitle.text);
        drag = view.GetComponent<LoadoutDragController>();
        foreach (var scroll in view.GetComponentsInChildren<ScrollRect>(true))
            scrollStarts.Add((scroll.content, scroll.content.anchoredPosition));
        previousModel.Click = () => ChangeModel(-1);
        nextModel.Click = () => ChangeModel(1);
        previousPage.Click = () => ChangePage(-1);
        nextPage.Click = () => ChangePage(1);
        fillButton.Click = () => ShowError(equipment?.FillMagazines());
        chamberButton.Click = () => ShowError(equipment?.Chamber());
        for (int i = 0; i < WeaponSlots.Length; i++)
        {
            var slot = WeaponSlots[i];
            selectors[i].Click = () => ShowError(equipment?.Select(slot));
        }
    }

    internal void Show(LobbyCanvas ui, LocalProfile profile, bool online, Action confirm, Action back,
        bool afterBattle = false)
    {
        page = 0;
        nickname.text = profile.Name;
        model.text = profile.Assets.ModelName(profile.Model);
        prompt.text = afterBattle ? "返回结算" : online ? "返回房间" : "选择地图";
        proceed.SetText(prompt.text);
        proceed.Click = confirmButton.Click = confirm;
        backButton.Click = back;

        // 预制体保留可预览的布局，只禁用窗口脚本。启用它会立即按当前地址请求快照。
        try
        {
            if (!drag) throw new InvalidOperationException("整备页缺少背包窗口、仓库标题或拖拽组件。");
            foreach (var (content, origin) in scrollStarts) content.anchoredPosition = origin;

            lobby = ui;
            var address = view.gameObject;
            inspect = EventBus.Global.Subscribe<string>(LoadoutChannels.InspectWeapon, address, view, OpenGunsmith);
            buildButton.Click = () => OpenGunsmith(heldGun);
            equipment = new WorkshopEquipment(profile, address);
            equipment.Connect(RefreshWeapon);
            view.enabled = true;
            ChangePage(0);
            if (!view.IsOpen) throw new InvalidOperationException("未收到本地仓库的初始状态。");
        }
        catch (Exception error)
        {
            // 返回原页面时由 MatchPanel 统一关闭本次窗口，不能留下半初始化的整备页。
            Debug.LogException(error, this);
            back();
            ui.Notify("整备界面载入失败，请检查背包配置。");
        }

        void OpenGunsmith(string id)
        {
            if (gunsmith || view.ConsumesEscape || !view.IsOpen) return;
            try
            {
                // 不切换 MatchPanel 页面。背包继续接收提交，关闭时保留当前仓库页和滚动位置。
                gunsmith = Instantiate(gunsmithPrefab, transform, false);
                gunsmith.Open(profile, id, CloseGunsmith, ui.Notify);
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
                CloseGunsmith();
                ui.Notify("无法打开武器构建，请检查装备和预览配置。");
            }
        }
    }

    private void ChangePage(int step)
    {
        if (equipment == null || drag.IsDragging || drag.IsWaiting) return;
        page = (page + step + LoadoutKit.PageCount) % LoadoutKit.PageCount;
        equipment.OpenPage(page);
        pageLabel.text = $"{page + 1}  /  {LoadoutKit.PageCount}";
    }

    private void ChangeModel(int direction)
    {
        if (equipment != null) model.text = equipment.ChangeModel(direction);
    }

    private void ShowError(string reason)
    {
        if (reason != null && lobby) lobby.Notify(reason);
    }

    // 仅依据控制器投影刷新界面，空手和近战状态不显示枪械操作。
    private void RefreshWeapon(WorkshopEquipment.Weapon weapon)
    {
        heldGun = weapon.GunId;
        for (int i = 0; i < selectors.Length; i++)
            selectors[i].SetPrimary(WeaponSlots[i] == weapon.Slot);
        view.GetComponent<LoadoutTemplateUI>().SetHeld(weapon.IsGun ? weapon.Slot : null);
        weaponName.text = weapon.Name ?? "空手";
        durability.text = weapon.IsGun ? $"耐久   {weapon.Durability:0}   /   {weapon.MaxDurability:0}" : "";
        magazine.text = !weapon.IsGun ? "" : weapon.Capacity == 0 ? "未装弹匣" : $"弹匣   {weapon.Rounds}   /   {weapon.Capacity}";
        chamber.text = !weapon.IsGun ? "" : weapon.Chambered ? "已上膛" : "空膛";
        chamberButton.gameObject.SetActive(weapon.CanChamber);
        fillButton.gameObject.SetActive(weapon.IsGun);
    }

    private void CloseGunsmith()
    {
        if (!gunsmith) return;
        closedFrame = Time.frameCount;
        gunsmith.gameObject.SetActive(false);
        Destroy(gunsmith.gameObject);
        gunsmith = null;
    }

    internal bool Tick()
    {
        equipment.Refresh();
        if (gunsmith)
        {
            gunsmith.Tick();
            return true;
        }
        // UGUI 的鼠标回调可能早于本帧的大厅快捷键。
        if (closedFrame == Time.frameCount) return true;
        return drag.IsDragging || drag.IsWaiting || drag.CancelledThisFrame;
    }

    internal void Close()
    {
        CloseGunsmith();
        inspect.Dispose();
        if (buildButton) buildButton.Click = null;
        lobby = null;
        // 先让窗口收到关窗快照并释放拖拽，再撤销界面监听。下一次打开仍使用同一个视图。
        var closing = equipment;
        equipment = null;
        closing?.Dispose();
        if (view) view.enabled = false;
        proceed.Click = confirmButton.Click = backButton.Click = null;
    }
}
