using System;
using TMPro;
using UnityEngine;
using static LobbyCanvas;

internal sealed class LobbyOptions
{
    private readonly LobbyCanvas ui;
    private readonly MatchSession session;
    private ushort lastPort = MatchCatalog.DefaultPort;

    internal LobbyOptions(LobbyCanvas ui, MatchSession session)
    {
        this.ui = ui;
        this.session = session;
    }

    private void Form(string title, string caption)
    {
        ui.Heading(title, caption);
        Fill(ui.Page, "选项", 226, 145, 895, 580, Ink);
        for (int i = 1; i <= 5; ++i) Fill(ui.Page, "分隔", 263, 158 + i * 86, 815, 1, Line);
    }

    private void Label(int line, string text) => ui.Label(ui.Page, text, 273, 166 + line * 86, 225, 70, 28, Muted);

    // 初始显示、按箭头和其他选项联动都通过同一个取值函数刷新。
    private Action Selector(int line, string title, Func<string> value, Action<int> change)
    {
        Label(line, title);
        int top = 174 + line * 86;
        var label = ui.Label(ui.Page, value(), 642, top, 350, 55, 28, White, TextAlignmentOptions.Center);
        void Refresh() => label.text = value();
        void Step(int delta) { change(delta); Refresh(); }
        ui.Button(ui.Page, "‹", 569, top, 65, () => Step(-1), false, 55, 33);
        ui.Button(ui.Page, "›", 998, top, 65, () => Step(1), false, 55, 33);
        return Refresh;
    }

    private Action Finish(string text, Action apply, Action cancel)
    {
        ui.Button(ui.Page, "返回", 272, 628, 190, cancel);
        ui.Button(ui.Page, text, 832, 628, 236, apply, true);
        ui.Prompt(text, apply, cancel);
        return apply;
    }

    internal Action Settings(Action back)
    {
        var profile = session.Profile;
        Form("游戏设置", "SETTINGS");
        Label(0, "玩家昵称");
        var field = ui.Field("昵称", profile.Name, 569, 172, 494, 16);
        int quality = profile.Quality;
        int volume = Mathf.RoundToInt(profile.Volume * 10);
        int sensitivity = Mathf.RoundToInt(profile.Sensitivity * 10);
        bool fullscreen = Screen.fullScreen;
        var choices = QualitySettings.names;
        Selector(1, "画面质量", () => choices[quality], d => quality = (quality + choices.Length + d) % choices.Length);
        Selector(2, "显示模式", () => fullscreen ? "全屏" : "窗口", _ => fullscreen = !fullscreen);
        Selector(3, "主音量", () => volume * 10 + "%", d => volume = Mathf.Clamp(volume + d, 0, 10));
        Selector(4, "鼠标灵敏度", () => $"{sensitivity * .1f:0.0} ×", d => sensitivity = Mathf.Clamp(sensitivity + d, 2, 30));

        return Finish("保存设置", () =>
        {
            string nickname = field.text.Trim();
            if (!LocalProfile.ValidName(nickname)) { ui.Notify("请填写 1 到 16 个字符的昵称"); return; }
            profile.Configure(nickname, quality, volume * .1f, sensitivity * .1f);
            if (fullscreen != Screen.fullScreen) Screen.fullScreen = fullscreen;
            back();
        }, back);
    }

    internal Action Create(bool editing, Action cancel)
    {
        Form(editing ? "房间设置" : "创建房间", "SYSTEM LINK");
        var room = session.Room;
        var mode = editing ? room.Mode : MatchMode.Coop;
        bool late = !editing || room.AllowLate;
        int limit = editing ? room.Limit : session.MaxPlayers;
        // 只在提交时应用地图，取消编辑时沿用当前房间和成员的准备状态。
        var maps = MatchCatalog.Maps;
        int map = Mathf.Max(0, Array.FindIndex(maps, entry => entry.Scene == session.MapScene));
        Selector(0, "地图", () => maps[map].Name,
            step => map = (map + maps.Length + step) % maps.Length);
        var refreshLate = Selector(3, "中途加入", () => late ? "允许" : "仅重连", _ => late = !late);
        Selector(1, "游戏模式", () => MatchPanel.ModeName(mode), step =>
        {
            var modes = MatchCatalog.OnlineModes;
            mode = modes[(Array.IndexOf(modes, mode) + step + modes.Length) % modes.Length];
            late = mode == MatchMode.Coop;
            refreshLate();
        });
        Selector(2, "人数上限", () => limit + " 人", d => limit = Mathf.Clamp(limit + d, 2, session.MaxPlayers));
        Label(4, "UDP 端口");
        TMP_InputField port = null;
        if (editing)
            ui.Label(ui.Page, session.Port.ToString(), 568, 510, 496, 70, 28, Muted, TextAlignmentOptions.Center);
        else port = ui.Field("端口", lastPort.ToString(), 569, 518, 494, 5, true);

        return Finish(editing ? "应用设置" : "创建房间", () =>
        {
            string scene = maps[map].Scene;
            if (!MatchCatalog.Available(scene)) { ui.Notify("本机缺少所选地图，请选择其他地图"); return; }
            if (editing)
            {
                if (limit < session.Room.Members.Length) { ui.Notify("人数上限不能少于当前成员数"); return; }
                session.Server.Configure(mode, limit, late, scene);
                cancel();
            }
            else if (!ushort.TryParse(port.text, out var value) || value == 0) ui.Notify("端口范围为 1 到 65535");
            else session.Host(mode, lastPort = value, limit, late, scene);
        }, cancel);
    }
}
