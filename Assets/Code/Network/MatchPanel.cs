using System;
using SDC.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using static LobbyCanvas;

// 对局前的页面只占用本机输入。战斗中打开菜单保持联网和物理运行。
internal sealed class MatchPanel : IDisposable
{
    private enum Screen { Home, Browse, Connect, Create, Room, Workshop, Settings, Confirm, Loading, Playing, Pause }
    private readonly MatchSession session;
    private readonly LobbyCanvas ui;
    private readonly RoomBrowser browser;
    private readonly LobbyOptions options;
    private TitleMenu title;
    private Workshop workshop;
    private Screen page = Screen.Playing;
    private Action confirm, back;
    private int entered;
    private Row[] members;
    private TMP_Text roomInfo, policy, prompt;
    private LobbyButton ready;
    private RectTransform pager;
    private int memberPage;
    private const int PerPage = 8;
    internal bool Visible => page != Screen.Playing;

    internal MatchPanel(MatchSession session, LobbyAssets assets)
    {
        this.session = session;
        ui = new LobbyCanvas(assets, session.transform);
        options = new LobbyOptions(ui, session);
        browser = new RoomBrowser(ui, session);
    }

    // 只有页面切换会销毁控件，成员和准备状态的更新不打断点击、焦点和提示。
    private void Open(Screen next, Action accept = null, Action cancel = null)
    {
        if (page == Screen.Browse) browser.Close();
        workshop?.Dispose();
        workshop = null;
        title = null;
        members = null;
        roomInfo = policy = prompt = null;
        ready = null;
        pager = null;
        bool wasVisible = Visible;
        page = next;
        if (Visible != wasVisible) LocalCursor.SetPointerActive(Visible);
        entered = Time.frameCount;
        confirm = accept;
        back = cancel;
        if (!Visible) ui.Hide();
        else if (next == Screen.Home) ui.Open(ui.Art.station);
        else ui.Open(MatchSession.Local && next != Screen.Loading ? null : ui.Art.focus);
    }

    internal void Home()
    {
        Open(Screen.Home);
        title = new TitleMenu(ui, OnCommand);
        if (session.Profile.Notice != null) Notify(session.Profile.Notice);
    }

    private void OnCommand(int index)
    {
        switch (index)
        {
            case 0: Equipment(); break;
            case 2:
                Open(Screen.Settings, cancel: Home);
                confirm = options.Settings(back);
                break;
            case 3: Confirm("退出游戏", "确定退出游戏？", () => Application.Quit(), Home); break;
            case 4: Configure(false); break;
            case 5: Browse(); break;
        }
    }

    internal void Browse()
    {
        Open(Screen.Browse, browser.JoinSelected, Home);
        browser.Show(back, () => Configure(false));
    }

    internal void Connecting()
    {
        Open(Screen.Connect, cancel: session.Leave);
        ui.Heading("连接中", "CONNECTING");
        ui.Label(ui.Page, "正在连接房主…", 244, 180, 900, 72, 38);
        ui.Button(ui.Page, "取消连接", 248, 290, 200, back);
    }

    // 切场景时解除上一页的输入和整备订阅。只有允许中止的阶段才接受 Esc。
    internal void Loading(string message, Action cancel = null)
    {
        Open(Screen.Loading, cancel: cancel);
        Picture(ui.Page, "SDC", ui.Art.mark, 878, 399, 164, 38);
        Fill(ui.Page, "载入状态", 380, 480, 1160, 120, Ink);
        Fill(ui.Page, "分隔线", 380, 480, 1160, 2, Gold);
        ui.Label(ui.Page, message, 410, 495, 1100, 90, 36, White, TextAlignmentOptions.Center);
        if (cancel == null) return;
        ui.Button(ui.Page, "取消", 832, 636, 256, back);
        Picture(ui.Page, "Esc", ui.Art.esc, 855, 644, 60, 38);
    }

    private void Configure(bool editing)
    {
        Open(Screen.Create, cancel: editing ? Waiting : Home);
        confirm = options.Create(editing, back);
    }

    internal void Waiting()
    {
        Open(Screen.Room, OnReady, LeaveRoom);
        bool host = session.Server != null;
        ui.Heading("房间大厅", "ROOM");
        roomInfo = ui.Label(ui.Page, "", 245, 122, 920, 56, 29, Gold);
        policy = ui.Label(ui.Page, "", 1000, 122, 686, 56, 24, Muted, TextAlignmentOptions.Right);
        if (host) ui.Button(ui.Page, "房间设置", 249, 756, 190, () => Configure(true));
        ui.Button(ui.Page, "角色整备", 1230, 756, 202, Equipment);
        ready = ui.Button(ui.Page, "", 1450, 756, 235, confirm, true);
        ui.Button(ui.Page, host ? "解散房间" : "离开房间", host ? 455 : 249, 756, 196, back);
        prompt = ui.Prompt("", confirm, back);
        ui.Label(ui.Page, "玩家", 270, 184, 255, 52, 26, Muted);
        ui.Label(ui.Page, "角色", 712, 184, 255, 52, 26, Muted);
        ui.Label(ui.Page, "身份", 1030, 184, 255, 52, 26, Muted);
        ui.Label(ui.Page, "状态", 1280, 184, 255, 52, 26, Muted);
        members = new Row[PerPage];
        RoomChanged();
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
            session.Leave, Waiting);
    }

    private void Kick(int row)
    {
        var member = session.Room.Members[memberPage * PerPage + row];
        Confirm("移出玩家", "确定将 " + member.Name + " 移出房间？",
            () => { session.Server.Kick(member.Id); Waiting(); }, Waiting);
    }

    internal void RoomChanged()
    {
        if (page != Screen.Room) return;
        var room = session.Room;
        bool waiting = session.Server is { CanLaunch: false };
        string action = session.Server != null ? (waiting ? "等待准备" : "开始游戏")
            : room.Running ? "进入对局" : room.Prepared ? "取消准备" : "准备";
        ready.SetPrimary(!waiting);
        ready.SetText(action);
        prompt.text = action;
        roomInfo.text = $"{session.Map}     /     {ModeName(room.Mode)}     /     {room.Members.Length} / {room.Limit} 人";
        policy.text = "UDP " + session.Port + "     ·     " + (room.AllowLate ? "允许中途加入" : "开局后仅限重连");
        ShowMembers(0);
    }

    private void ShowMembers(int step)
    {
        var room = session.Room;
        int pages = (room.Members.Length + PerPage - 1) / PerPage;
        memberPage = (Mathf.Min(memberPage, pages - 1) + pages + step) % pages;
        if (pages > 1 && !pager)
        {
            pager = Rect(ui.Page, "成员翻页", 827, 757, 293, 55);
            ui.Button(pager, "上一页", 0, 0, 140, () => ShowMembers(-1));
            ui.Button(pager, "下一页", 153, 0, 140, () => ShowMembers(1));
        }
        if (pager) pager.gameObject.SetActive(pages > 1);

        for (int i = 0; i < PerPage; i++)
        {
            int index = memberPage * PerPage + i;
            bool visible = index < room.Members.Length;
            var row = members[i];
            if (row != null) row.Bar.gameObject.SetActive(visible);
            if (!visible) continue;
            if (row == null)
            {
                row = members[i] = new Row(ui, "成员", 240 + 56 * i, 27, 45, 487, 805, 1055, 1334);
                int slot = i;
                if (session.Server != null)
                    row.Action = ui.Button(row.Bar.transform, "移出", 1340, 8, 110, () => Kick(slot), false, 40, 22);
            }
            var member = room.Members[index];
            bool own = room.Self == member.Id;
            row.Select(own);
            if (row.Action) row.Action.gameObject.SetActive(!own);
            row.Cells[0].text = own ? member.Name + "   · 我" : member.Name;
            row.Cells[1].text = ModelName(member.Model);
            row.Cells[2].text = index == 0 ? "房主" : "玩家";
            row.Cells[3].text = member.Ready ? (room.Running ? "游戏中" : "已准备") : "未准备";
            row.Cells[3].color = member.Ready ? Gold : Muted;
        }
    }

    private void Equipment()
    {
        bool online = MatchSession.IsOnline;
        // 即使上一条准备还在途中，也按可靠通道顺序撤销它。
        if (online && session.Server == null) session.Ready(false);
        Open(Screen.Workshop, online ? ReturnToRoom : session.Solo, online ? ReturnToRoom : Home);
        workshop = new Workshop(ui, session.Profile, online, confirm, back);
    }

    private void ReturnToRoom()
    {
        if (session.Server != null) session.Server.Publish();
        else session.Ready(false);
        Waiting();
    }

    internal void EnterGame()
    {
        Open(Screen.Playing);
        session.Profile.Flush();
    }

    private void Pause()
    {
        MatchSession.Local.CancelWeaponInput();
        Open(Screen.Pause, EnterGame, EnterGame);
        string info = !MatchSession.IsOnline ? "单机游戏" : ModeName(session.Room.Mode) + "    ·    对局仍在进行";
        ui.Heading("游戏菜单", "SESSION");
        ui.Label(ui.Page, info, 246, 180, 1240, 64, 31, Muted);
        ui.Button(ui.Page, "继续游戏", 246, 297, 330, EnterGame, true);
        string leave = session.Server != null ? "结束房间" : "退出对局";
        ui.Button(ui.Page, leave, 246, 376, 330, () =>
            Confirm(leave, session.Server != null ? "确定结束所有玩家的对局？" :
                MatchSession.IsOnline ? "离线角色仍可能受伤。重连可接回未被替换的角色。" : "确定结束本次单机对局？", session.Leave, Pause));
    }

    private void Confirm(string titleText, string message, Action yes, Action no)
    {
        Open(Screen.Confirm, yes, no);
        ui.Heading(titleText, "CONFIRM");
        ui.Label(ui.Page, message, 245, 198, 1380, 63, 32);
        ui.Button(ui.Page, "确认", 245, 300, 200, yes, true);
        ui.Button(ui.Page, "取消", 468, 300, 200, no);
    }

    internal static string ModeName(MatchSession.Mode mode) => mode switch
    {
        MatchSession.Mode.Coop => "合作 PvE",
        MatchSession.Mode.Versus => "对战 PvP",
        MatchSession.Mode.Mixed => "混合 PvPvE",
        _ => "单机"
    };
    internal static string ModelName(byte model) => model == 1 ? "照小兔" : "默认角色";
    internal void Notify(string message) => ui.Notify(message);

    internal void Tick()
    {
        if (entered == Time.frameCount) return;
        var k = Keyboard.current;
        if (!Visible)
        {
            if (k != null && (k.escapeKey.wasPressedThisFrame || k.f6Key.wasPressedThisFrame))
            {
                var window = MatchSession.Local.GetComponentInChildren<RPG4.LoadoutTemplate.LoadoutWindowUI>(true);
                if (window && window.IsOpen)
                {
                    // 拖动中的 Esc 只取消本次操作，兼容窗口和输入在同帧的两种执行顺序。
                    if (!k.escapeKey.wasPressedThisFrame || !window.ConsumesEscape) window.Close();
                    return;
                }
                Pause();
            }
            return;
        }
        ui.Tick();
        if (page == Screen.Home) { title.Tick(); return; }
        if (page == Screen.Browse) browser.Tick();
        if (workshop?.Tick() == true || k == null) return;
        var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        if (selected && selected.GetComponent<TMP_InputField>() is { isFocused: true }) return;
        if (k.escapeKey.wasPressedThisFrame || page == Screen.Pause && k.f6Key.wasPressedThisFrame) back?.Invoke();
        else if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) confirm?.Invoke();
        else if (page == Screen.Room)
        {
            if (k.leftArrowKey.wasPressedThisFrame) ShowMembers(-1);
            if (k.rightArrowKey.wasPressedThisFrame) ShowMembers(1);
        }
    }

    public void Dispose()
    {
        workshop?.Dispose();
        if (Visible) LocalCursor.SetPointerActive(false);
        ui.Destroy();
    }
}
