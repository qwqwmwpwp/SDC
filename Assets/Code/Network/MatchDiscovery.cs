using System;
using System.Collections.Generic;
using System.Net;
using Mirror;
using Mirror.Discovery;
using UnityEngine;

internal struct FindRoom : NetworkMessage { public int Version; }
internal struct RoomListing : NetworkMessage
{
    public Guid Id;
    public int Version, Count, Limit;
    public string Host, Scene, Map;
    public ushort Port;
    public MatchMode Mode;
    public RoomPhase Phase;
    public bool AllowLate;
    internal bool Running => Phase != RoomPhase.Waiting;
    internal bool Compatible => Version == OnlineSession.Protocol;

    internal bool Matches(in RoomListing other) =>
        Id == other.Id && Version == other.Version && Count == other.Count && Limit == other.Limit &&
        Host == other.Host && Scene == other.Scene && Map == other.Map && Port == other.Port &&
        Mode == other.Mode && Phase == other.Phase && AllowLate == other.AllowLate;
}

// 房间只公布浏览列表需要的信息，地址取 UDP 响应来源，准备装备和重连标识不参与广播。
internal sealed class MatchDiscovery : NetworkDiscoveryBase<FindRoom, RoomListing>
{
    internal sealed class Entry
    {
        internal RoomListing Room;
        internal IPAddress Source;
        internal string Address => Source.ToString();
        internal double Expires;
    }

    internal readonly List<Entry> Entries = new();
    internal int Revision { get; private set; }
    private OnlineSession host;
    private Action<string> notify;
    private double nextExpiry;
    internal void Initialize(Action<string> onNotice)
    {
        notify = onNotice;
        secretHandshake = 0x5344434c414e3031L;
    }

    // 动态添加，传输只在房主创建房间后可用，不在启动界面自动监听。
    public override void Start() { }

    internal void Advertise(OnlineSession session, Transport kcp)
    {
        host = session;
        transport = kcp;
        try { AdvertiseServer(); }
        catch (Exception) { notify("无法广播房间，仍可使用 IP 直连"); }
    }

    // 列表只负责触发刷新，套接字生命周期由发现组件管理。
    internal void Refresh() => BroadcastDiscoveryRequest();

    internal void Close()
    {
        StopDiscovery();
        host = null;
        transport = null;
    }

    internal void Search()
    {
        Entries.Clear();
        Revision++;
        try
        {
            StartDiscovery();
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            // 房主刚退出时，Windows 会把已关闭端口的 ICMP 回包当作下一次 UDP 读取失败。
            // 与 KCP 监听端相同，仅对发现套接字忽略这种无连接回执。
            const int udpConnectionReset = unchecked((int)0x9800000C);
            clientUdpClient.Client.IOControl(udpConnectionReset, new byte[4], null);
#endif
        }
        catch (Exception) { notify("无法搜索局域网，请使用 IP 直连"); }
    }

    internal void Expire()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (Entries.Count == 0 || now < nextExpiry) return;
        nextExpiry = now + 10d;
        for (int i = Entries.Count - 1; i >= 0; --i)
        {
            double expires = Entries[i].Expires;
            if (expires <= now) { Entries.RemoveAt(i); Revision++; }
            else nextExpiry = Math.Min(nextExpiry, expires);
        }
    }

    protected override FindRoom GetRequest() => new FindRoom { Version = OnlineSession.Protocol };
    protected override RoomListing ProcessRequest(FindRoom request, IPEndPoint endpoint)
    {
        if (host == null) return default;
        var room = host.Room;
        if (room.Members == null) return default;
        return new RoomListing
        {
            Id = room.Id, Version = OnlineSession.Protocol, Count = room.Members.Length, Limit = room.Limit,
            Host = host.Profile.Name, Scene = room.Scene, Map = MatchCatalog.MapName(room.Scene),
            Port = host.Port, Mode = room.Mode, Phase = room.Phase, AllowLate = room.AllowLate && host.Accepting
        };
    }

    protected override void ProcessResponse(RoomListing response, IPEndPoint endpoint)
    {
        if (clientUdpClient == null || response.Id == Guid.Empty || response.Port == 0 ||
            response.Limit < 2 || response.Limit > 32 || response.Count < 1 || response.Count > response.Limit ||
            !LocalProfile.ValidName(response.Host) || string.IsNullOrEmpty(response.Map) || response.Map.Length > 30 ||
            Array.IndexOf(MatchCatalog.OnlineModes, response.Mode) < 0) return;
        double expires = Time.realtimeSinceStartupAsDouble + 10d;
        foreach (var entry in Entries)
        {
            if (entry.Room.Id != response.Id) continue;
            entry.Expires = expires;
            if (entry.Source.Equals(endpoint.Address) && entry.Room.Matches(response)) return;
            entry.Room = response;
            entry.Source = endpoint.Address;
            Revision++;
            return;
        }
        if (Entries.Count >= 128) return;
        Entries.Add(new Entry { Room = response, Source = endpoint.Address, Expires = expires });
        Revision++;
    }
}
