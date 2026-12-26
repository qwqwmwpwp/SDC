using System;
using SDC.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

// 对局前的页面只占用本机输入。战斗中打开菜单保持联网和物理运行。
internal sealed class MatchPanel : IDisposable
{
    private readonly MatchSession session;
    private readonly LobbyCanvas ui;
    private MonoBehaviour page;
    private Action confirm, back;
    private int entered;
    internal bool Visible => page != null;

    internal MatchPanel(MatchSession session, LobbyCanvas ui)
    {
        this.session = session;
        this.ui = ui;
        ui.Initialize();
        ui.home.Init((RectTransform)ui.transform, OnCommand);
        ui.browse.Init(session, ui);
    }

    private void ClosePage()
    {
        if (!page) return;
        if (page == ui.browse) ui.browse.Close();
        if (page == ui.workshop) ui.workshop.Close();
        ui.Close(page);
    }

    // 切页先结束旧页面的临时会话，再切换输入。战斗中只有暂停和确认页需要透出场景。
    private void Open(MonoBehaviour next, Action accept = null, Action cancel = null)
    {
        bool wasVisible = Visible;
        ClosePage();
        page = next;
        if (Visible != wasVisible)
        {
            session.SetMenuOpen(Visible);
            LocalCursor.SetPointerActive(Visible);
        }
        entered = Time.frameCount;
        confirm = accept;
        back = cancel;
        ui.Show(page, session.Local && (next == ui.pause || next == ui.confirm));
    }

    internal void Home()
    {
        Open(ui.home);
        ui.home.Show();
        if (session.Profile.Notice != null) Notify(session.Profile.Notice);
    }

    private void OnCommand(int index)
    {
        switch (index)
        {
            case 0: Equipment(); break;
            case 2:
                Open(ui.settings, cancel: Home);
                confirm = ui.settings.Show(session, ui, back);
                break;
            case 3: Confirm("退出游戏", "确定退出游戏？", () => Application.Quit(), Home); break;
            case 4: Configure(false); break;
            case 5: Browse(); break;
        }
    }

    internal void Browse()
    {
        Open(ui.browse, ui.browse.JoinSelected, Home);
        ui.browse.Show(back, () => Configure(false));
    }

    internal void Connecting()
    {
        Open(ui.connect, cancel: session.CancelEntry);
        ui.connect.Show(null, null, back);
    }

    internal void Loading(string message, Action cancel = null)
    {
        Open(ui.loading, cancel: cancel);
        ui.loading.Show(message, null, back);
    }

    private void Configure(bool editing)
    {
        if (session.Profile.RaidPending) { Recovery(); return; }
        Open(ui.create, cancel: editing ? Waiting : Home);
        confirm = ui.create.Show(session, ui, editing, back);
    }

    internal void Waiting()
    {
        Open(ui.room, OnReady, LeaveRoom);
        ui.room.Show(session, session.Profile.Assets, () => Configure(true), Equipment, confirm, back, Kick);
    }

    private void OnReady()
    {
        if (session.Server != null) session.Server.Launch();
        else session.Ready(!session.Room.Prepared);
    }

    private void LeaveRoom()
    {
        bool host = session.Server != null;
        Confirm(host ? "解散房间" : "离开房间", host ? "其他玩家将返回联机大厅。" : "确定退出当前房间？",
            session.CancelEntry, Waiting);
    }

    private void Kick(RoomMember member)
    {
        Confirm("移出玩家", "确定将 " + member.Name + " 移出房间？",
            () => { session.Server.Kick(member.Id); Waiting(); }, Waiting);
    }

    internal void RoomChanged()
    {
        if (page == ui.room) ui.room.Refresh();
    }

    private void Equipment()
    {
        if (session.Profile.RaidPending) { Recovery(); return; }
        bool online = session.IsOnline;
        // 即使上一条准备还在途中，也按可靠通道顺序撤销它。
        if (online && session.Server == null) session.Ready(false);
        Open(ui.workshop, online ? ReturnToRoom : ChooseMap, online ? ReturnToRoom : Home);
        ShowWorkshop(online, false);
    }

    // 上一次窗口已经关闭。只在绑定新窗口之前领取，避免旧窗口继续操作被替换的整备库存。
    private void ShowWorkshop(bool online, bool afterBattle)
    {
        var profile = session.Profile;
        var note = profile.PendingItems > 0 ? profile.ClaimItems() : null;
        ui.workshop.Show(ui, profile, online, confirm, back, afterBattle);
        if (!string.IsNullOrEmpty(note)) Notify(note);
    }

    private void ChooseMap()
    {
        Open(ui.pause, session.Solo, Equipment);
        ui.pause.Show("单机行动    ·    阵亡或超时仅保留保险箱    ·    Esc 返回整备",
            confirm, () => { session.CycleMap(); ChooseMap(); }, "选择地图", "切换地图", "进入" + session.Map);
    }

    // 掉线后优先允许接回原角色。显式结束恢复流程才解锁出战前的整备。
    internal void Recovery()
    {
        Open(ui.confirm, Browse, ConfirmRecovery);
        ui.confirm.Show("可以重连原房间。若主机已关闭，可恢复出战前装备，放弃本局未结算的收获。",
            confirm, back, "等待重连", "恢复整备", "查找房间");
    }

    private void ConfirmRecovery() => Confirm("恢复整备", "放弃等待原对局的结算结果？此操作无法撤销。",
        () => { session.Profile.AbortRaid(); Home(); }, Recovery);

    internal void Report()
    {
        Open(ui.pause, AfterBattle, session.DismissResult);
        ui.pause.Show(session.ResultDetail, confirm, session.CanWatch ? session.Watch : session.CanReturn ? back : null,
            session.ResultTitle, session.CanWatch ? "观战队友" : session.IsOnline ? "离开房间" : "返回首页", "返回整备");
    }

    internal void RefreshReport()
    {
        if (page == ui.pause && session.HasResult) Report();
    }

    internal bool EnterObservation()
    {
        if (page != ui.pause || !session.HasResult) return false;
        EnterGame();
        return true;
    }

    internal void EndBattle()
    {
        if (page != ui.workshop) Report();
        else Notify("本局已结束，可以在结算页返回首页。");
    }

    // 保持当前地图模拟，整备动作不向房间发准备消息。
    private void AfterBattle()
    {
        Open(ui.workshop, Report, Report);
        ShowWorkshop(false, true);
    }

    private void ReturnToRoom()
    {
        if (session.Server != null) session.Server.Publish();
        else session.Ready(false);
        Waiting();
    }

    internal void EnterGame()
    {
        Open(null);
        session.Profile.Flush();
    }

    private void Pause()
    {
        Open(ui.pause, EnterGame, EnterGame);
        string info = !session.IsOnline ? "单机游戏" : ModeName(session.Room.Mode) + "    ·    对局仍在进行";
        ui.pause.Show(info, EnterGame, () => Confirm("放弃行动", "放弃后只保留保险箱及箱内物品，确定离场？",
            () => session.SendAction(RaidAction.Abandon), Pause), "游戏菜单", "放弃行动", "继续游戏");
    }

    private void Confirm(string titleText, string message, Action yes, Action no)
    {
        Open(ui.confirm, yes, no);
        ui.confirm.Show(message, yes, no, titleText, "取消", "确认");
    }

    internal static string ModeName(MatchMode mode) => mode switch
    {
        MatchMode.Coop => "合作 PvE",
        MatchMode.Versus => "对战 PvP",
        MatchMode.Mixed => "混合 PvPvE",
        _ => "单机"
    };
    internal void Notify(string message) => ui.Notify(message);

    internal void Tick()
    {
        if (entered == Time.frameCount) return;
        var k = Keyboard.current;
        if (!Visible)
        {
            if (k != null && (k.escapeKey.wasPressedThisFrame || k.f6Key.wasPressedThisFrame))
            {
                if (session.EndObservation()) return;
                if (session.BattleUI && session.BattleUI.TryCloseBackpack(k.escapeKey.wasPressedThisFrame)) return;
                Pause();
            }
            return;
        }
        ui.Tick();
        if (page == ui.home) { ui.home.Tick(); return; }
        if (page == ui.browse) ui.browse.Tick();
        if ((page == ui.workshop && ui.workshop.Tick()) || k == null) return;
        var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        if (selected && selected.GetComponent<TMP_InputField>() is { isFocused: true }) return;
        if (k.escapeKey.wasPressedThisFrame || page == ui.pause && k.f6Key.wasPressedThisFrame) back?.Invoke();
        else if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) confirm?.Invoke();
        else if (page == ui.room)
        {
            if (k.leftArrowKey.wasPressedThisFrame) ui.room.Turn(-1);
            if (k.rightArrowKey.wasPressedThisFrame) ui.room.Turn(1);
        }
    }

    public void Dispose()
    {
        if (Visible) LocalCursor.SetPointerActive(false);
        if (ui)
        {
            ClosePage();
            ui.gameObject.SetActive(false);
        }
    }
}
