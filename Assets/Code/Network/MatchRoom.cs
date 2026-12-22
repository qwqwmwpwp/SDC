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
    public bool Ready;
}

internal struct RoomState : NetworkMessage
{
    public Guid Id;
    public string Scene;
    public uint Self, Revision;
    public MatchSession.Mode Mode;
    public int Limit;
    public bool Running, AllowLate;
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
internal struct MapLoadedMessage : NetworkMessage { public Guid Room; public uint Revision; }
internal struct RoomOffer : NetworkMessage { public Guid Room; }
internal struct JoinSeat : NetworkMessage { public Guid Key; public string Name; public byte Model; }
internal struct JoinDenied : NetworkMessage { public string Reason; }
internal struct LeaveActor : NetworkMessage { public uint Id; }

// 入座时只分配成员编号。Mirror 的就绪表示可以接收战场消息，与玩家点击准备分开。
internal sealed class MatchRoom
{
    internal sealed class Seat
    {
        internal Guid Key;
        internal uint Id;
        internal string Name;
        internal byte Model;
        internal NetworkConnectionToClient Peer;
        internal LoadoutKit Kit;
        internal Player Actor;
        internal bool Loaded;
        internal double LoadDeadline;
        internal bool Ready => Key == Guid.Empty || Kit != null || Actor;
    }

    private enum Admission { Connected, Offered, Denied }
    private readonly MatchSession session;
    private readonly Dictionary<NetworkConnectionToClient, (Admission Step, double Deadline)> pending = new();
    // 开局后保留已校验的装备或已生成的角色，断线席位按离开顺序等待重连或被替换。
    private readonly List<Seat> seats = new();
    private readonly List<Seat> absent = new();
    private RoomState state;
    private int Online => seats.Count;
    internal bool CanLaunch => !state.Running && seats.TrueForAll(seat => seat.Ready);
    internal bool HasObservers => seats.Exists(seat => seat.Peer?.isReady == true);

    internal MatchRoom(MatchSession session, MatchSession.Mode mode, int limit, bool late, string scene)
    {
        this.session = session;
        state = new RoomState
        {
            Id = Guid.NewGuid(), Self = session.NextId(), Mode = mode, Limit = limit, AllowLate = late, Revision = 1,
            Scene = scene
        };
        seats.Add(new Seat { Id = state.Self, Name = session.Profile.Name, Model = session.Profile.Model });
        NetworkServer.OnConnectedEvent += peer =>
            pending.Add(peer, (Admission.Connected, Time.realtimeSinceStartupAsDouble + MatchSession.JoinTimeout));
        NetworkServer.OnDisconnectedEvent += Left;
        NetworkServer.RegisterHandler<JoinMatch>(Join, false);
        NetworkServer.RegisterHandler<JoinSeat>(Admit, false);
        NetworkServer.RegisterHandler<PrepareSeat>(Prepare);
        NetworkServer.RegisterHandler<MapLoadedMessage>(Loaded);
        // 只有主机发完初始角色和库存才能开放战场消息。客户端的 Ready 回执不提前放行。
        NetworkServer.ReplaceHandler<ReadyMessage>(_ => { });
        SyncRoom();
    }

    internal void Shutdown() => NetworkServer.OnDisconnectedEvent -= Left;

    internal void Tick()
    {
        foreach (var invite in pending)
        {
            if (Time.realtimeSinceStartupAsDouble < invite.Value.Deadline) continue;
            invite.Key.Disconnect();
            break;
        }

        if (!state.Running) return;
        // 只等待已经承诺进场的成员。中途加入者在大厅整备期间没有加载超时。
        foreach (var seat in seats)
        {
            if (seat.Peer == null || seat.Loaded || !seat.Ready ||
                Time.realtimeSinceStartupAsDouble < seat.LoadDeadline) continue;
            seat.Peer.Disconnect();
            return;
        }
        if (MatchSession.Local || !session.MapLoaded) return;
        if (seats.Exists(s => s.Peer != null && s.Ready && !s.Loaded)) return;

        // 第一批角色同时开始模拟，避免加载快的玩家提前开火或慢端尚未入场就已受伤。
        foreach (var seat in seats)
            if (seat.Ready) Spawn(seat);
        session.StartBattle(state.Mode);
        foreach (var seat in seats)
            if (seat.Peer != null && seat.Actor) session.Attach(seat.Peer, seat.Actor);
    }

    // 只有已入座、已准备并确认本轮地图的连接才能接收战场消息。
    private void Loaded(NetworkConnectionToClient peer, MapLoadedMessage message)
    {
        if (!state.Running || message.Room != state.Id || message.Revision != state.Revision ||
            peer.authenticationData is not Seat seat || seat.Peer != peer || !seat.Ready || seat.Loaded) return;
        seat.Loaded = true;
        if (!MatchSession.Local) return;

        if (seat.Actor) seat.Actor.SetRemoteOwner(peer);
        else
        {
            Spawn(seat);
            foreach (var other in seats)
                if (other.Peer?.isReady == true) session.SendSpawn(other.Peer, seat.Actor);
        }
        session.Attach(peer, seat.Actor);
    }

    private void Join(NetworkConnectionToClient peer, JoinMatch request)
    {
        if (!pending.TryGetValue(peer, out var invite) || invite.Step != Admission.Connected) return;
        if (request.Version != MatchSession.Protocol)
        {
            Reject(peer, "请使用相同版本加入");
            return;
        }
        pending[peer] = (Admission.Offered, invite.Deadline);
        peer.Send(new RoomOffer { Room = state.Id });
    }

    private void Reject(NetworkConnectionToClient peer, string reason)
    {
        peer.Send(new JoinDenied { Reason = reason });
        peer.authenticationData = null;
        peer.isAuthenticated = false;
        pending[peer] = (Admission.Denied, Time.realtimeSinceStartupAsDouble + 1d);
    }

    private void Admit(NetworkConnectionToClient peer, JoinSeat request)
    {
        if (!pending.TryGetValue(peer, out var invite) || invite.Step != Admission.Offered) return;
        if (request.Key == Guid.Empty || !LocalProfile.ValidName(request.Name) || request.Model > 1)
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
                if (oldest.Actor)
                {
                    NetworkServer.SendToAll(new LeaveActor { Id = oldest.Id }, sendToReadyOnly: true);
                    session.Remove(oldest.Actor);
                }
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

    private void Left(NetworkConnectionToClient peer)
    {
        if (pending.Remove(peer) || peer.authenticationData is not Seat seat || seat.Peer != peer) return;
        seats.Remove(seat);
        seat.Peer = null;
        seat.Loaded = false;
        seat.LoadDeadline = 0d;
        if (state.Running && seat.Ready)
        {
            absent.Add(seat);
            if (seat.Actor && seat.Actor.Owner == peer) seat.Actor.SetRemoteOwner(null);
        }
        SyncRoom();
    }

    internal void Kick(uint id)
    {
        var seat = seats.Find(s => s.Id == id);
        if (state.Running || seat?.Peer == null) return;
        seats.Remove(seat);
        Reject(seat.Peer, "房主已将你移出房间");
        SyncRoom();
    }

    internal void Configure(MatchSession.Mode mode, int limit, bool late, string scene)
    {
        if (state.Running || limit < Online || !Battlefield.Available(scene)) return;
        if (state.Mode == mode && state.Limit == limit && state.AllowLate == late && state.Scene == scene) return;
        state.Scene = scene;
        state.Mode = mode;
        state.Limit = limit;
        state.AllowLate = late;
        ++state.Revision;
        foreach (var seat in seats) seat.Kit = null;
        SyncRoom();
    }

    private void Prepare(NetworkConnectionToClient peer, PrepareSeat request)
    {
        if (peer.authenticationData is not Seat seat || seat.Peer != peer || state.Running && seat.Ready) return;
        if (request.Revision != state.Revision || request.Model > 1)
        {
            peer.Send(new RoomNotice { Text = "房间配置已变更，请重新准备" });
            return;
        }
        bool wasReady = seat.Ready;
        seat.Kit = null;
        if (request.Equipment != null &&
            !session.PrepareKit(request.Model, request.Equipment, out seat.Kit, out string error))
            peer.Send(new RoomNotice { Text = error });
        if (wasReady == seat.Ready && seat.Model == request.Model) return;
        seat.Model = request.Model;
        SyncRoom();
    }

    internal void Launch()
    {
        if (!CanLaunch) return;
        if (!session.PrepareLocalKit(out seats[0].Kit)) return;
        state.Running = true;
        SyncRoom();
    }

    private void Spawn(Seat seat)
    {
        seat.Actor = session.SpawnHuman(seat.Id, state.Mode, seat.Peer, seat.Model, seat.Kit);
        seat.Kit = null;
    }

    internal void Publish()
    {
        if (state.Running || seats[0].Model == session.Profile.Model) return;
        seats[0].Model = session.Profile.Model;
        SyncRoom();
    }

    // Mirror 发送时立即序列化，人数不变可复用成员数组。
    private void SyncRoom()
    {
        if (state.Members?.Length != Online) state.Members = new RoomMember[Online];
        for (int i = 0; i < Online; ++i)
        {
            var seat = seats[i];
            state.Members[i] = new RoomMember { Id = seat.Id, Name = seat.Name, Model = seat.Model, Ready = seat.Ready };
        }
        session.SetRoom(state);
        var message = state;
        foreach (var seat in seats)
        {
            if (seat.Peer == null || seat.Peer.isReady) continue;
            // 首次告知载入时开始计时，其他成员进出房间不会重置该期限。
            if (state.Running && seat.Ready && seat.LoadDeadline == 0d)
                seat.LoadDeadline = Time.realtimeSinceStartupAsDouble + 60d;
            message.Self = seat.Id;
            seat.Peer.Send(message);
        }
    }
}
