using System;
using TMPro;
using UnityEngine;

internal sealed class RoomOptions : MonoBehaviour
{
    [SerializeField] private TMP_Text title, currentPort;
    [SerializeField] private TMP_InputField port;
    [SerializeField] private LobbySelector map, mode, limit, lateJoin, viewDistance;
    [SerializeField] private LobbyFormActions actions;
    private ushort lastPort = MatchCatalog.DefaultPort;

    internal Action Show(MatchSession session, LobbyCanvas ui, bool editing, Action cancel)
    {
        title.text = editing ? "房间设置" : "创建房间";
        currentPort.gameObject.SetActive(editing);
        port.gameObject.SetActive(!editing);
        if (editing) currentPort.text = session.Port.ToString();
        else port.SetTextWithoutNotify(lastPort.ToString());

        var room = session.Room;
        var selectedMode = editing ? room.Mode : MatchMode.Coop;
        bool late = !editing || room.AllowLate;
        int capacity = editing ? room.Limit : session.MaxPlayers;
        int minimum = ActorInterest.MinimumDistance(session.Profile.Role.ManifestCatalog);
        int distance = editing ? room.ViewDistance : Mathf.Max(ActorInterest.DefaultDistance, minimum);
        // 只在提交时应用地图，取消编辑时沿用当前房间和成员的准备状态。
        var maps = MatchCatalog.Maps;
        int index = Mathf.Max(0, Array.FindIndex(maps, entry => entry.Scene == session.MapScene));
        map.Bind(() => maps[index].Name, step => index = (index + maps.Length + step) % maps.Length);
        var refreshLate = lateJoin.Bind(() => late ? "允许" : "仅重连", _ => late = !late);
        mode.Bind(() => MatchPanel.ModeName(selectedMode), step =>
        {
            var modes = MatchCatalog.OnlineModes;
            selectedMode = modes[(Array.IndexOf(modes, selectedMode) + step + modes.Length) % modes.Length];
            late = selectedMode == MatchMode.Coop;
            refreshLate();
        });
        limit.Bind(() => capacity + " 人", d => capacity = Mathf.Clamp(capacity + d, 2, session.MaxPlayers));
        viewDistance.Bind(() => distance + " m", d => distance = ActorInterest.ClampDistance(distance + d * 10, minimum));

        return actions.Bind(() =>
        {
            string scene = maps[index].Scene;
            if (!MatchCatalog.Available(scene)) { ui.Notify("本机缺少所选地图，请选择其他地图"); return; }
            if (editing)
            {
                if (capacity < session.Room.Members.Length) { ui.Notify("人数上限不能少于当前成员数"); return; }
                session.Server.Configure(selectedMode, capacity, late, scene, distance);
                cancel();
            }
            else if (!ushort.TryParse(port.text, out var value) || value == 0) ui.Notify("端口范围为 1 到 65535");
            else session.Host(selectedMode, lastPort = value, capacity, late, scene, distance);
        }, cancel, editing ? "应用设置" : "创建房间");
    }

    private void OnDisable()
    {
        map.Clear();
        mode.Clear();
        limit.Clear();
        lateJoin.Clear();
        viewDistance.Clear();
        actions.Clear();
    }
}
