using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
internal sealed class RoomBrowser : MonoBehaviour
{
    [Serializable]
    private struct Row
    {
        public Image bar;
        public LobbyButton hit;
        public TMP_Text host, map, players, mode, status;
    }

    [SerializeField] private Row[] rows;
    [SerializeField] private Sprite selectedRow;
    [SerializeField] private TMP_Text empty, pages;
    [SerializeField] private GameObject pagination;
    [SerializeField] private TMP_InputField ip, port;
    [SerializeField] private LobbyButton previous, next, direct, createRoom, join, cancel, refresh;
    private LobbyCanvas ui;
    private MatchSession session;
    private List<MatchDiscovery.Entry> Entries => session.Discovery.Entries;
    private int PageSize => rows.Length;
    private Guid selected, clicked;
    private int revision, index, first;
    private double searched, lastClick;
    private string address = "127.0.0.1", udp = MatchCatalog.DefaultPort.ToString();

    internal void Init(MatchSession session, LobbyCanvas ui)
    {
        this.ui = ui;
        this.session = session;
        previous.Click = () => Turn(-1);
        next.Click = () => Turn(1);
        direct.Click = Direct;
        join.Click = JoinSelected;
        refresh.Click = Refresh;
        // 行只绑定一次，翻页和搜索结果变化后从当前页起点计算目标。
        for (int i = 0; i < rows.Length; i++)
        {
            int line = i;
            rows[i].hit.Click = () => Click(first + line);
            rows[i].hit.Hover = () => Select(first + line);
        }
    }

    internal void Show(Action back, Action create)
    {
        createRoom.Click = create;
        cancel.Click = back;
        ip.SetTextWithoutNotify(address);
        port.SetTextWithoutNotify(udp);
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
        createRoom.Click = cancel.Click = null;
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
        if (session.Profile.RaidPending) return session.Profile.PendingRound == room.Id ? null : "请先处理上一局";
        if (room.Count >= room.Limit) return "已满员";
        if (room.Running && !room.AllowLate && !session.HasKey(room.Id)) return "仅限重连";
        return null;
    }

    private void Redraw()
    {
        first = index / PageSize * PageSize;
        empty.gameObject.SetActive(Entries.Count == 0);
        pagination.SetActive(Entries.Count > PageSize);
        pages.text = Entries.Count == 0 ? "" : $"第 {first / PageSize + 1} / {(Entries.Count + PageSize - 1) / PageSize} 页";
        for (int i = 0; i < PageSize; i++)
        {
            bool visible = first + i < Entries.Count;
            var row = rows[i];
            row.bar.gameObject.SetActive(visible);
            if (!visible) continue;
            var r = Entries[first + i].Room;
            row.bar.overrideSprite = r.Id == selected ? selectedRow : null;
            row.host.text = r.Host;
            row.map.text = r.Map;
            row.players.text = r.Count + "/" + r.Limit;
            row.mode.text = MatchPanel.ModeName(r.Mode);
            row.status.text = Blocked(r) ?? (!r.Running ? "等待中" : session.WasDeployed(r.Id) ? "尝试重连" :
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
            rows[previous - first].bar.overrideSprite = null;
            rows[index - first].bar.overrideSprite = selectedRow;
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
        address = entry.Address;
        udp = r.Port.ToString();
        session.Join(address, r.Port);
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
