using System;
using System.Collections.Generic;
using Mirror;
using RPG4.LoadoutTemplate;
using UnityEngine;

internal struct RoomMember
{
    public uint Id;
    public string Name;
    public byte Model;
    public bool Ready, Playing;
}

internal struct RoomState : NetworkMessage
{
    public Guid Id;
    public string Scene;
    public uint Self, Revision;
    public MatchMode Mode;
    public int Limit, ViewDistance;
    public RoomPhase Phase;
    public bool AllowLate;
    public bool Running => Phase != RoomPhase.Waiting;
    public RoomMember[] Members;
    public bool Prepared
    {
        get
        {
            foreach (var member in Members)
                if (member.Id == Self) return member.Ready;
            return false;
        }
    }
}

internal struct PrepareSeat : NetworkMessage
{
    public uint Revision;
    public byte Model;
    public byte[] Equipment;
}

internal struct RoomNotice : NetworkMessage { public string Text; }
internal struct JoinMatch : NetworkMessage { public int Version; }
internal struct RoomOffer : NetworkMessage { public Guid Room; }
internal struct JoinSeat : NetworkMessage { public Guid Key; public string Name; public byte Model; }
internal struct JoinDenied : NetworkMessage { public string Reason; }
internal struct LeaveActor : NetworkMessage { public uint Id; }

// 入座时只分配成员编号。Mirror 的就绪表示可以接收战场消息，与玩家点击准备分开。
internal sealed class MatchRoom
{
    internal enum Entry : byte { Loading, Loaded, Syncing, Confirmed, Playing }

    internal sealed class Seat
    {
        internal readonly Dictionary<uint, ActorInterest.Subscription> Observed = new();
        internal readonly List<(uint Id, ObservationWindow Window)> Departed = new();
        internal Guid Key;
        internal uint Id;
        internal string Name;
        internal byte Model;
        internal NetworkConnectionToClient Peer;
        internal LoadoutKit Kit;
        internal PlayerSync Sync;
        internal bool Initial;
        internal Entry Step;
        internal double EntryDeadline;
        internal bool Ready => Key == Guid.Empty || Kit != null || Sync != null;
        internal bool Receiving => Step is Entry.Syncing or Entry.Confirmed or Entry.Playing;
    }

    private enum Admission { Connected, Offered, Denied }
    private readonly OnlineSession session;
    private readonly Dictionary<NetworkConnectionToClient, (Admission Step, double Deadline)> pending = new();
    // 开局后保留已校验的装备或已生成的角色，断线席位按离开顺序等待重连或被替换。
    private readonly List<Seat> seats = new();
    private readonly List<Seat> absent = new();
    private readonly int minimumDistance;
    internal readonly ActorInterest Interest;
    private RoomState state;
    private int Online => seats.Count;
    internal bool CanLaunch => !state.Running && seats.TrueForAll(seat => seat.Ready);
    internal bool HasObservers => seats.Exists(seat => seat.Peer?.isReady == true);

    internal IReadOnlyList<Seat> Seats => seats;
    internal bool WaitingForMaps => seats.Exists(s => s.Initial && s.Step == Entry.Loading);
    internal bool WaitingForData => seats.Exists(s => s.Initial && s.Step != Entry.Confirmed);

    // 同一席位可能先后绑定不同连接，迟到的确认必须属于当前这次连接。
    internal Seat Member(NetworkConnectionToClient peer) =>
        peer?.authenticationData is Seat seat && seat.Peer == peer &&
        (seat.Sync == null || seat.Sync.Session == session) ? seat : null;

    // 上行战斗操作只由已获放行的本人发起。Mirror 就绪只代表可接收战场更新。
    internal PlayerSync OwnedBy(NetworkConnectionToClient peer, uint? id = null)
    {
        var seat = Member(peer);
        if (seat == null || seat.Step != Entry.Playing || !peer.isReady ||
            id.HasValue && id != seat.Id) return null;
        var sync = seat.Sync;
        return sync?.Owner == peer && sync.Actor && sync.Actor.isActiveAndEnabled ? sync : null;
    }

    // 全量快照缺版时允许申请本人库存，不能借此提前开窗或换枪。
    internal PlayerSync Syncing(NetworkConnectionToClient peer, uint id)
    {
        var seat = Member(peer);
        return seat != null && seat.Id == id && peer.isReady && seat.Receiving ? seat.Sync : null;
    }

    // 重连接收私有快照和增量期间仍由主机驱动原角色，确认后才转交运动控制。
    internal NetworkConnectionToClient Recipient(PlayerSync sync)
    {
        if (sync.Owner != null || sync.Actor.IsLocal || sync.Actor.IsBot) return sync.Owner;
        foreach (var seat in seats)
            if (seat.Sync == sync && seat.Receiving) return seat.Peer;
        return null;
    }

    // 建立房主席位并只注册本局成员协议。
    internal MatchRoom(OnlineSession session, MatchMode mode, int limit, bool late, string scene, int viewDistance)
    {
        this.session = session;
        minimumDistance = ActorInterest.MinimumDistance(session.Profile.Role.ManifestCatalog);
        Interest = new ActorInterest(seats, minimumDistance);
        state = new RoomState
        {
            Id = Guid.NewGuid(), Self = session.NextId(), Mode = mode, Limit = limit, AllowLate = late, Revision = 1,
            Scene = scene, ViewDistance = ActorInterest.ClampDistance(viewDistance, minimumDistance)
        };
        seats.Add(new Seat { Id = state.Self, Name = session.Profile.Name, Model = session.Profile.Model });
        NetworkServer.OnConnectedEvent += peer =>
            pending.Add(peer, (Admission.Connected, Time.realtimeSinceStartupAsDouble + OnlineSession.JoinTimeout));
        NetworkServer.OnDisconnectedEvent += Left;
        NetworkServer.RegisterHandler<JoinMatch>(Join, false);
        NetworkServer.RegisterHandler<JoinSeat>(Admit, false);
        NetworkServer.RegisterHandler<PrepareSeat>(Prepare);
        // 只有主机发完初始角色和库存才能开放战场消息。客户端的 Ready 回执不提前放行。
        NetworkServer.ReplaceHandler<ReadyMessage>(_ => { });
        SyncRoom();
    }

    // 主动关闭时停止处理个人掉线。
    internal void Shutdown() => NetworkServer.OnDisconnectedEvent -= Left;

    // 对超时的未入座连接和待入场成员分别回收。
    internal void Tick()
    {
        foreach (var invite in pending)
        {
            if (Time.realtimeSinceStartupAsDouble < invite.Value.Deadline) continue;
            invite.Key.Disconnect();
            break;
        }

        // 等待主机和同伴时不扣本人的时间。载图和数据确认各有独立期限。
        if (!state.Running) return;
        foreach (var seat in seats)
        {
            if (seat.Peer == null || seat.EntryDeadline == 0d ||
                Time.realtimeSinceStartupAsDouble < seat.EntryDeadline) continue;
            seat.Peer.Disconnect();
            break;
        }
    }

    // 版本相符才允许申请席位。
    private void Join(NetworkConnectionToClient peer, JoinMatch request)
    {
        if (!pending.TryGetValue(peer, out var invite) || invite.Step != Admission.Connected) return;
        if (request.Version != OnlineSession.Protocol)
        {
            Reject(peer, "请使用相同版本加入");
            return;
        }
        pending[peer] = (Admission.Offered, invite.Deadline);
        peer.Send(new RoomOffer { Room = state.Id });
    }

    // 给出拒绝原因，短暂保留连接以便可靠消息发出。
    private void Reject(NetworkConnectionToClient peer, string reason)
    {
        peer.Send(new JoinDenied { Reason = reason });
        peer.authenticationData = null;
        peer.isAuthenticated = false;
        pending[peer] = (Admission.Denied, Time.realtimeSinceStartupAsDouble + 1d);
    }

    // 先尝试恢复原席位，容量不足时只替换已离线者。
    private void Admit(NetworkConnectionToClient peer, JoinSeat request)
    {
        if (!pending.TryGetValue(peer, out var invite) || invite.Step != Admission.Offered) return;
        if (request.Key == Guid.Empty || !LocalProfile.ValidName(request.Name) || !session.Profile.Assets.ValidModel(request.Model))
        {
            Reject(peer, "玩家信息无效");
            return;
        }
        Guid key = request.Key;
        bool connected = seats.Exists(s => s.Key == key);
        if (connected || Online >= state.Limit)
        {
            Reject(peer, connected ? "原连接尚未断开，请稍后重试" : "房间已满");
            return;
        }
        var seat = absent.Find(s => s.Key == key);
        if (seat == null)
        {
            if (state.Running && !state.AllowLate)
            {
                Reject(peer, "对局已经开始，仅允许原成员重连");
                return;
            }
            if (Online + absent.Count >= state.Limit)
            {
                var oldest = absent[0];
                absent.RemoveAt(0);
                if (oldest.Sync != null) session.Remove(oldest.Sync);
            }
            seat = new Seat { Key = key, Id = session.NextId(), Name = request.Name, Model = request.Model };
        }
        else absent.Remove(seat);

        pending.Remove(peer);
        peer.authenticationData = seat;
        peer.isAuthenticated = true;
        seat.Peer = peer;
        seats.Add(seat);
        if (seat.Ready) seats.Sort((a, b) => a.Id.CompareTo(b.Id));
        SyncRoom();
    }

    // 脱离首批等待，按实际入场状态保存装备或角色。
    private void Left(NetworkConnectionToClient peer)
    {
        if (pending.Remove(peer) || peer.authenticationData is not Seat seat || seat.Peer != peer) return;
        seats.Remove(seat);
        seat.Observed.Clear();
        seat.Departed.Clear();
        seat.Peer = null;
        seat.Initial = false;
        seat.Step = Entry.Loading;
        seat.EntryDeadline = 0d;
        if (state.Running && seat.Ready)
        {
            absent.Add(seat);
            session.Detach(seat);
        }
        SyncRoom();
    }

    // 仅准备阶段可以移出远端成员。
    internal void Kick(uint id)
    {
        var seat = seats.Find(s => s.Id == id);
        if (state.Running || seat?.Peer == null) return;
        seats.Remove(seat);
        Reject(seat.Peer, "房主已将你移出房间");
        SyncRoom();
    }

    // 配置变化使原准备清单失效。
    internal void Configure(MatchMode mode, int limit, bool late, string scene, int viewDistance)
    {
        if (state.Running || limit < Online || !MatchCatalog.Available(scene)) return;
        viewDistance = ActorInterest.ClampDistance(viewDistance, minimumDistance);
        if (state.Mode == mode && state.Limit == limit && state.AllowLate == late &&
            state.Scene == scene && state.ViewDistance == viewDistance) return;
        state.Scene = scene;
        state.ViewDistance = viewDistance;
        state.Mode = mode;
        state.Limit = limit;
        state.AllowLate = late;
        ++state.Revision;
        foreach (var seat in seats) seat.Kit = null;
        SyncRoom();
    }

    // 按当前地图和角色配置校验整备清单。
    private void Prepare(NetworkConnectionToClient peer, PrepareSeat request)
    {
        if (peer.authenticationData is not Seat seat || seat.Peer != peer || state.Running && seat.Ready) return;
        if (request.Revision != state.Revision || !session.Profile.Assets.ValidModel(request.Model))
        {
            peer.Send(new RoomNotice { Text = "房间配置已变更，请重新准备" });
            return;
        }
        bool wasReady = seat.Ready;
        seat.Kit = null;
        if (request.Equipment != null &&
            !session.Profile.Assets.PrepareKit(request.Equipment, out seat.Kit, out string error))
            peer.Send(new RoomNotice { Text = error });
        if (wasReady == seat.Ready && seat.Model == request.Model) return;
        seat.Model = request.Model;
        SyncRoom();
    }

    // 确认首批准备完成后请求开局。
    internal void Launch()
    {
        if (CanLaunch) session.RequestStart();
    }

    // 只在锁定开局名单时标记首批。后加入和重新连接的成员独立等待。
    internal void PublishPhase(RoomPhase phase)
    {
        if (phase == RoomPhase.Loading)
            foreach (var seat in seats) seat.Initial = seat.Peer != null;
        state.Phase = phase;
        SyncRoom(phase == RoomPhase.Playing);
    }

    internal void Publish()
    {
        if (state.Running || seats[0].Model == session.Profile.Model) return;
        seats[0].Model = session.Profile.Model;
        SyncRoom();
    }

    // Mirror 发送时立即序列化，人数不变可复用成员数组。
    internal void SyncRoom(bool includePlaying = false)
    {
        if (state.Members?.Length != Online) state.Members = new RoomMember[Online];
        for (int i = 0; i < Online; ++i)
        {
            var seat = seats[i];
            state.Members[i] = new RoomMember
            {
                Id = seat.Id, Name = seat.Name, Model = seat.Model, Ready = seat.Ready,
                Playing = seat.Peer == null ? state.Phase == RoomPhase.Playing : seat.Step == Entry.Playing
            };
        }
        session.SetRoom(state);
        var message = state;
        foreach (var seat in seats)
        {
            if (seat.Peer == null || !includePlaying && seat.Peer.isReady) continue;
            // 首次告知载入时开始计时，其他成员进出房间不会重置该期限。
            if (state.Running && seat.Ready && seat.Step == Entry.Loading && seat.EntryDeadline == 0d)
                seat.EntryDeadline = Time.realtimeSinceStartupAsDouble + 60d;
            message.Self = seat.Id;
            seat.Peer.Send(message);
        }
    }
}
