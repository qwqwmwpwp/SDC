using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using static LobbyCanvas;

internal sealed class RoomBrowser
{
    private const int PageSize = 10;
    private readonly LobbyCanvas ui;
    private readonly MatchSession session;
    private List<MatchDiscovery.Entry> Entries => session.Discovery.Entries;
    private Row[] rows;
    private TMP_Text empty, pages;
    private RectTransform pagination;
    private TMP_InputField ip, port;
    private Guid selected, clicked;
    private int revision, index, first;
    private double searched, lastClick;
    private string address = "127.0.0.1", udp = MatchCatalog.DefaultPort.ToString();

    internal RoomBrowser(LobbyCanvas ui, MatchSession session)
    {
        this.ui = ui;
        this.session = session;
    }

    internal void Show(Action back, Action create)
    {
        Picture(ui.Page, "局域网联机", ui.Art.emptyList, 0, 0, 1920, 1080);
        rows = new Row[PageSize];
        empty = ui.Label(ui.Page, "", 225, 199, 1472, 75, 28, Muted, TextAlignmentOptions.Center);
        pagination = Rect(ui.Page, "分页", 225, 747, 1472, 50);
        pages = ui.Label(pagination, "", 150, 0, 1160, 50, 24, Muted, TextAlignmentOptions.Center);
        ui.Button(pagination, "上一页", 0, 1, 138, () => Turn(-1), false, 47, 22);
        ui.Button(pagination, "下一页", 1334, 1, 138, () => Turn(1), false, 47, 22);
        Fill(ui.Page, "直连", 225, 803, 1472, 82, Ink);
        ui.Label(ui.Page, "主机地址", 253, 814, 142, 56, 25, Muted);
        ip = ui.Field("IP 地址", address, 391, 816, 440, 125);
        port = ui.Field("端口", udp, 849, 816, 127, 5, true);
        ui.Button(ui.Page, "直接连接", 999, 816, 190, Direct);
        ui.Button(ui.Page, "创建房间", 1474, 816, 196, create);
        Hit(Fill(ui.Page, "加入房间", 233, 1004, 222, 60, Color.clear), JoinSelected);
        Hit(Fill(ui.Page, "返回", 475, 1004, 158, 60, Color.clear), back);
        Hit(Fill(ui.Page, "刷新", 1565, 1004, 145, 60, Color.clear), Refresh);
        first = index = 0;
        clicked = Guid.Empty;
        revision = -1;
        searched = Time.realtimeSinceStartupAsDouble;
        session.Discovery.Search();
        Tick();
    }

    internal void Close()
    {
        session.Discovery.Close();
        rows = null;
        empty = pages = null;
        ip = port = null;
        pagination = null;
    }

    private void Refresh()
    {
        searched = Time.realtimeSinceStartupAsDouble;
        session.Discovery.Refresh();
    }

    internal void Tick()
    {
        session.Discovery.Expire();
        if (revision != session.Discovery.Revision)
        {
            revision = session.Discovery.Revision;
            index = Mathf.Max(0, Entries.FindIndex(x => x.Room.Id == selected));
            if (Entries.Count > 0) selected = Entries[index].Room.Id;
            Redraw();
        }
        if (Entries.Count == 0)
            empty.text = Time.realtimeSinceStartupAsDouble - searched < 2 ? "正在搜索局域网房间…" : "暂未发现房间，可使用主机地址直接连接。";
        var k = Keyboard.current;
        if (k == null || ip.isFocused || port.isFocused) return;
        if (k.f5Key.wasPressedThisFrame) Refresh();
        else if (k.upArrowKey.wasPressedThisFrame) Select(index - 1);
        else if (k.downArrowKey.wasPressedThisFrame) Select(index + 1);
        else if (k.leftArrowKey.wasPressedThisFrame) Turn(-1);
        else if (k.rightArrowKey.wasPressedThisFrame) Turn(1);
    }

    private string Blocked(RoomListing room)
    {
        if (!room.Compatible) return "版本不同";
        if (!MatchCatalog.Available(room.Scene)) return "缺少地图";
        if (room.Count >= room.Limit) return "已满员";
        if (room.Running && !room.AllowLate && !session.HasKey(room.Id)) return "仅限重连";
        return null;
    }

    private void Redraw()
    {
        first = index / PageSize * PageSize;
        empty.gameObject.SetActive(Entries.Count == 0);
        pagination.gameObject.SetActive(Entries.Count > PageSize);
        pages.text = Entries.Count == 0 ? "" : $"第 {first / PageSize + 1} / {(Entries.Count + PageSize - 1) / PageSize} 页";
        for (int i = 0; i < PageSize; i++)
        {
            bool visible = first + i < Entries.Count;
            if (rows[i] != null) rows[i].Bar.gameObject.SetActive(visible);
            if (!visible) continue;
            if (rows[i] == null)
            {
                int line = i;
                rows[i] = new Row(ui, "房间", 173 + 56 * i, 30, 47, 427, 755, 966, 1299, 1472);
                Hit(rows[i].Bar, () => Click(first + line), () => Select(first + line));
            }
            var r = Entries[first + i].Room;
            rows[i].Select(r.Id == selected);
            var cells = rows[i].Cells;
            cells[0].text = r.Host;
            cells[1].text = r.Map;
            cells[2].text = r.Count + "/" + r.Limit;
            cells[3].text = MatchPanel.ModeName(r.Mode);
            cells[4].text = Blocked(r) ?? (!r.Running ? "等待中" : session.WasDeployed(r.Id) ? "尝试重连" :
                !r.AllowLate ? "仅限重连" : r.Phase == RoomPhase.Playing ? "游戏中" : "载入中");
        }
    }

    private void Click(int n)
    {
        Select(n);
        if (clicked == selected && Time.unscaledTimeAsDouble - lastClick < .4) JoinSelected();
        lastClick = Time.unscaledTimeAsDouble;
        clicked = selected;
    }

    private void Select(int n)
    {
        if (n < 0 || n >= Entries.Count || index == n) return;
        int previous = index;
        index = n;
        selected = Entries[n].Room.Id;
        if (index / PageSize != previous / PageSize) Redraw();
        else
        {
            rows[previous - first].Select(false);
            rows[index - first].Select(true);
        }
    }
    private void Turn(int step) => Select(first + step * PageSize);

    internal void JoinSelected()
    {
        if (Entries.Count == 0) { Direct(); return; }
        var entry = Entries[index];
        var r = entry.Room;
        string reason = Blocked(r);
        if (reason != null) { ui.Notify(reason); return; }
        session.Join(address = entry.Address, r.Port);
        udp = r.Port.ToString();
    }

    private void Direct()
    {
        address = ip.text.Trim();
        udp = port.text.Trim();
        if (address.Length == 0 || !ushort.TryParse(udp, out ushort value) || value == 0)
        { ui.Notify("请输入主机地址和有效端口"); return; }
        session.Join(address, value);
    }
}
