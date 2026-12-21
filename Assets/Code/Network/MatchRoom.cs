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
internal struct JoinMatch : NetworkMessage { public int Version; public string Scene; }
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
        internal bool Ready => Key == Guid.Empty || Kit != null || Actor;
    }

    private enum Admission { Connected, Offered, Denied }
    private readonly MatchSession session;
    private readonly Dictionary<NetworkConnectionToClient, (Admission Step, double Deadline)> pending = new();
    // 在线席位以房主开头。断线后只保留已生成角色，按断线先后等待重连或被替换。
    private readonly List<Seat> seats = new();
    private readonly List<Seat> absent = new();
    private RoomState state;
    private int Online => seats.Count;
    internal bool CanLaunch => !state.Running && seats.TrueForAll(seat => seat.Ready);
    internal bool HasObservers => seats.Exists(seat => seat.Peer?.isReady == true);

    internal MatchRoom(MatchSession session, MatchSession.Mode mode, int limit, bool late)
    {
        this.session = session;
        state = new RoomState
        {
            Id = Guid.NewGuid(), Self = session.NextId(), Mode = mode, Limit = limit, AllowLate = late, Revision = 1
        };
        seats.Add(new Seat { Id = state.Self, Name = session.Profile.Name, Model = session.Profile.Model });
        NetworkServer.OnConnectedEvent += peer =>
            pending.Add(peer, (Admission.Connected, Time.realtimeSinceStartupAsDouble + MatchSession.JoinTimeout));
        NetworkServer.OnDisconnectedEvent += Left;
        NetworkServer.RegisterHandler<JoinMatch>(Join, false);
        NetworkServer.RegisterHandler<JoinSeat>(Admit, false);
        NetworkServer.RegisterHandler<PrepareSeat>(Prepare);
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
    }

    private void Join(NetworkConnectionToClient peer, JoinMatch request)
    {
        if (!pending.TryGetValue(peer, out var invite) || invite.Step != Admission.Connected) return;
        if (request.Version != MatchSession.Protocol || request.Scene != session.gameObject.scene.name)
        {
            Reject(peer, "请使用相同版本和地图加入");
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
                NetworkServer.SendToAll(new LeaveActor { Id = oldest.Id }, sendToReadyOnly: true);
                session.Remove(oldest.Actor);
            }
            seat = new Seat { Key = key, Id = session.NextId(), Name = request.Name, Model = request.Model };
        }
        else absent.Remove(seat);

        pending.Remove(peer);
        peer.authenticationData = seat;
        peer.isAuthenticated = true;
        seat.Peer = peer;
        seats.Add(seat);
        if (seat.Actor)
        {
            seats.Sort((a, b) => a.Id.CompareTo(b.Id));
            seat.Actor.SetRemoteOwner(peer);
        }
        SyncRoom();
    }

    private void Left(NetworkConnectionToClient peer)
    {
        if (pending.Remove(peer) || peer.authenticationData is not Seat seat || seat.Peer != peer) return;
        seats.Remove(seat);
        seat.Peer = null;
        if (seat.Actor)
        {
            absent.Add(seat);
            seat.Actor.SetRemoteOwner(null);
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

    internal void Configure(MatchSession.Mode mode, int limit, bool late)
    {
        if (state.Running || limit < Online) return;
        if (state.Mode == mode && state.Limit == limit && state.AllowLate == late) return;
        state.Mode = mode;
        state.Limit = limit;
        state.AllowLate = late;
        ++state.Revision;
        foreach (var seat in seats) seat.Kit = null;
        SyncRoom();
    }

    private void Prepare(NetworkConnectionToClient peer, PrepareSeat request)
    {
        if (peer.authenticationData is not Seat seat || seat.Peer != peer || seat.Actor) return;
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
        if (state.Running && seat.Ready)
        {
            Spawn(seat);
            foreach (var other in seats)
                if (other.Peer?.isReady == true) session.SendSpawn(other.Peer, seat.Actor);
        }
        SyncRoom();
    }

    internal void Launch()
    {
        if (!CanLaunch) return;
        if (!session.PrepareLocalKit(out seats[0].Kit)) return;
        state.Running = true;
        foreach (var seat in seats) Spawn(seat);
        session.StartBattle(state.Mode);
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
            // 开局、重连和中途加入共用入口。先发初始快照，再发最后一次大厅状态。
            if (seat.Actor) session.Attach(seat.Peer, seat.Actor);
            message.Self = seat.Id;
            seat.Peer.Send(message);
        }
    }
}
