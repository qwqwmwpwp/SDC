using System;
using System.Collections.Generic;
using kcp2k;
using Mirror;
using Entry = MatchRoom.Entry;
using Seat = MatchRoom.Seat;
using UnityEngine;

// 一次主机或客机连接独享的状态。房间在载图期间保留，断线只解除席位与同步对象的关联。
internal sealed partial class OnlineSession : IDisposable, IBattleReplication
{
    internal const int Protocol = 11;
    private const double SyncTimeout = 30d;
    internal const double JoinTimeout = 12d;
    private readonly Dictionary<uint, PlayerSync> actors = new();
    private readonly HashSet<Guid> returnKeys;
    private Guid offeredRoom;
    private byte[] preparedEquipment;
    private readonly bool background;
    private readonly double sampleInterval;
    private readonly KcpTransport transport;
    private uint nextId;
    private double nextSample, joinDeadline;
    private Battlefield battle;
    private bool disposed, released;

    internal readonly LocalProfile Profile;
    internal readonly bool IsServer;
    internal ushort Port => transport.Port;
    internal MatchRoom Server { get; private set; }
    internal RoomState Room { get; private set; }
    // 观战者再次看到自己的尸体时，它也是普通公开副本。
    internal PlayerSync Local => settledClient ? null : Find(Room.Self);
    internal string DisconnectReason { get; private set; }
    internal bool CanPlay => IsServer ? Room.Phase == RoomPhase.Playing : released;
    internal event Action StartRequested;
    internal event Action<bool> RoomChanged;
    internal event Action Entered;
    internal event Action<string> Notice;

    // 会话独占传输层，退出时还原后台运行设置。
    internal OnlineSession(GameObject host, LocalProfile profile, HashSet<Guid> keys,
        bool server, ushort port, int motionRate)
    {
        Profile = profile;
        returnKeys = keys;
        IsServer = server;
        sampleInterval = 1d / Mathf.Clamp(motionRate, 10, 50);
        background = Application.runInBackground;
        transport = host.AddComponent<KcpTransport>();
        transport.Port = port;
        Transport.active = transport;
        Application.runInBackground = true;
    }

    // 主机直接使用本地角色，只为远端操作者注册上行消息。
    internal void Host(int capacity, MatchMode mode, int limit, bool late, string scene, MatchDiscovery discovery,
        int viewDistance)
    {
        NetworkServer.Listen(capacity);
        Server = new MatchRoom(this, mode, limit, late, scene, viewDistance);
        NetworkServer.RegisterHandler<MapLoadedMessage>(Loaded);
        NetworkServer.RegisterHandler<InventoryConfirmed>(Confirmed);
        ActorMessages.RegisterServer(Server);
        InventoryNetwork.RegisterServer(Server);
        CombatNetwork.RegisterServer(Server);
        RegisterRaidServer();
        discovery.Advertise(this, transport);
    }

    // 连接前注册所有下行处理器，避免首批房间或角色消息抢先到达。
    internal void Join(string address)
    {
        joinDeadline = Time.realtimeSinceStartupAsDouble + JoinTimeout;
        NetworkClient.OnConnectedEvent += Connected;
        NetworkClient.OnDisconnectedEvent += () => DisconnectReason ??= "连接已断开";
        NetworkClient.OnErrorEvent += (error, _) => DisconnectReason ??= "连接失败  " + error;
        NetworkClient.RegisterHandler<JoinDenied>(Denied);
        NetworkClient.RegisterHandler<RoomOffer>(RequestSeat);
        NetworkClient.RegisterHandler<RoomState>(SetRoom);
        NetworkClient.RegisterHandler<RoomNotice>(m => Notify(m.Text));
        NetworkClient.RegisterHandler<SpawnActor>(ReceiveSpawn);
        NetworkClient.RegisterHandler<EnterBattle>(Enter);
        NetworkClient.RegisterHandler<LeaveActor>(m => Remove(Find(m.Id)));
        ActorMessages.RegisterClient(this);
        InventoryNetwork.RegisterClient(this);
        CombatNetwork.RegisterClient(this);
        RegisterRaidClient();
        NetworkClient.Connect(address);
    }

    // 房间只发起请求，开始时机由对局入口判断。
    internal void RequestStart() => StartRequested?.Invoke();
    internal uint NextId() => ++nextId;
    // 只查本局尚未回收的角色。
    internal PlayerSync Find(uint id) => actors.TryGetValue(id, out var sync) ? sync : null;

    // 先协商协议，战场由房间指定，直连与列表加入使用同一条路径。
    private void Connected()
    {
        NetworkClient.connection.isAuthenticated = true;
        NetworkClient.Send(new JoinMatch { Version = Protocol });
    }

    // 档案标识用于阻止同一人重复出战。恢复控制还需要原来的出战编号。
    private void RequestSeat(RoomOffer offer)
    {
        offeredRoom = offer.Room;
        if (Profile.RaidPending && Profile.PendingRound != offer.Room)
        {
            DisconnectReason = "上一局尚未结算，请先重连或处理未完成的出战";
            return;
        }
        if (Profile.Aborted(offer.Room))
        {
            DisconnectReason = "已放弃恢复本局，不能重复入场";
            return;
        }
        NetworkClient.Send(new JoinSeat
        {
            Key = Profile.PlayerKey, Name = Profile.Name, Model = Profile.Model,
            Resume = Profile.PendingActor
        });
    }

    // 等候区已有房号；补入失败或原席位被回收时也可能尚未收到 RoomState。
    private void Denied(JoinDenied message)
    {
        if (!released && !settledClient && message.Unreleased != 0 && message.Room == offeredRoom &&
            (Room.Id == Guid.Empty || Room.Id == message.Room && Room.Self == message.Unreleased))
        {
            Profile.CancelEntry(message.Room, message.Unreleased);
            returnKeys.Remove(message.Room);
        }
        DisconnectReason = message.Reason;
    }

    // 收到载图通知就锁住这次出战。此时断线仍可恢复主机保留的清单，普通房间成员不锁档。
    internal void SetRoom(RoomState state)
    {
        if (ended) return;
        bool entered = !IsServer && Room.Self == 0;
        Room = state;
        if (!IsServer)
        {
            returnKeys.Add(state.Id);
            if (!MatchCatalog.Available(state.Scene))
            {
                DisconnectReason = "本机缺少房间指定的地图";
                return;
            }
            if (state.Running && state.Prepared && !settledClient)
            {
                // 主机可能先锁定首批，随后才收到取消准备。此时本机可能已经打开整备并修改库存。
                if (!Profile.RaidPending && (preparedEquipment == null ||
                    !Profile.TryGetEquipment(out var current, out _) || !ReferenceEquals(preparedEquipment, current)))
                {
                    DisconnectReason = "准备状态或装备已变更，请重新加入房间整备";
                    return;
                }
                Profile.BeginRaid(state.Id, state.Self);
                if (Profile.PendingRound != state.Id || Profile.PendingActor != state.Self)
                {
                    DisconnectReason = "原出战编号不匹配，已保留本机装备";
                    return;
                }
                preparedEquipment = null;
            }
        }
        RoomChanged?.Invoke(entered);
    }

    // 只在准备时上传整备清单。
    internal void Ready(bool value)
    {
        if (IsServer || Room.Self == 0 || battle || Room.Running && Room.Prepared) return;
        byte[] data = null;
        if (value && !Profile.TryGetEquipment(out data, out string error)) { Notify(error); return; }
        preparedEquipment = data;
        NetworkClient.Send(new PrepareSeat { Revision = Room.Revision, Model = Profile.Model, Equipment = data });
    }

    // 向当前大厅页面传递连接提示。
    internal void Notify(string text) => Notice?.Invoke(text);

    // 记录载入完成的战场并报告对应房间版本。
    internal void MapReady(Battlefield field)
    {
        battle = field;
        if (!IsServer && NetworkClient.isConnected)
            NetworkClient.Send(new MapLoadedMessage { Room = Room.Id, Revision = Room.Revision });
    }

    bool IBattleReplication.Retained(uint id) => Server.Interest.Retained(id);

    void IBattleReplication.Attach(Player actor)
    {
        if (actor.IsBot || actor.IsLocal)
        {
            Bind(actor, null);
            return;
        }
        foreach (var seat in Server.Seats)
        {
            if (seat.Id != actor.ActorId) continue;
            seat.Sync = Bind(actor, seat.Peer);
            return;
        }
        throw new InvalidOperationException("远端角色缺少对应的房间席位。");
    }

    void IBattleReplication.Detach(uint id)
    {
        Server.Interest.Forget(id);
        if (actors.Remove(id, out var sync)) sync.Dispose();
    }

    // 只在角色激活前接入同步。权威侧已有库存，客机在此绑定副本。
    private PlayerSync Bind(Player actor, NetworkConnectionToClient owner)
    {
        var sync = new PlayerSync(this, actor, owner);
        actors.Add(actor.ActorId, sync);
        sync.Inventory = new InventorySession(sync, actor.Inventory);
        return sync;
    }

    // 地图确认只解除首批的载图等待，后来者即使先到也不参与首批计数。
    private void Loaded(NetworkConnectionToClient peer, MapLoadedMessage message)
    {
        var seat = Server.Member(peer);
        if (!Room.Running || message.Room != Room.Id || message.Revision != Room.Revision ||
            seat == null || !seat.Ready || seat.Step != Entry.Loading) return;
        seat.Step = Entry.Loaded;
        seat.EntryDeadline = 0d;
        if (Room.Phase == RoomPhase.Playing) Attach(seat);
    }

    // 首批在敌人生成前登记观察范围，重连沿用原角色并恢复观察。
    private void PreparePlayer(Seat seat)
    {
        if (seat.Sync == null) battle.SpawnHuman(seat.Id, Room.Mode, false, seat.Model, seat.Kit, seat.Initial);
        seat.Sync.Actor.Record.ObservationRadius = ActorInterest.PrefetchRadius(Room.ViewDistance);
    }

    // 先确定全部初始位置，再为各连接选择附近实体。
    internal void PrepareFirstPlayers()
    {
        foreach (var seat in Server.Seats)
            if (seat.Initial) PreparePlayer(seat);
    }

    // 只向锁定的首批席位发送初始化数据。
    internal void SendInitialStates()
    {
        foreach (var seat in Server.Seats)
            if (seat.Initial) Attach(seat);
    }

    // 本人最后发送。Mirror 就绪只开放后续增量，不开放战斗请求。
    // 迟入者只接收已放行实体和本人，不提前暴露其他尚未确认的补入者。
    private void Attach(Seat seat)
    {
        if (!seat.Initial)
        {
            if (!Server.ContinueOrRevoke(seat)) return;
            PreparePlayer(seat);
        }
        seat.Step = Entry.Syncing;
        if (!seat.Initial) battle.World.PrepareObservation();
        seat.EntryDeadline = Time.realtimeSinceStartupAsDouble + SyncTimeout;
        RefreshNearby(seat);
        Server.Interest.Refresh(seat, seat.Sync, seat.Sync.Actor.Record.Position);
        NetworkServer.SetClientReady(seat.Peer);
    }

    private void RefreshNearby(Seat seat)
    {
        ActorInterest.Expire(seat);
        if (!ObservationCenter(seat, out var center))
        {
            Server.Interest.Stop(seat);
            return;
        }
        foreach (var sync in actors.Values)
            if (sync != seat.Sync && (seat.Initial || sync.HasEntered))
                Server.Interest.Refresh(seat, sync, center);
    }

    private void RefreshObservers()
    {
        var seats = Server.Seats;
        for (int i = 0; i < seats.Count; ++i)
            if ((seats[i].Receiving || seats[i].Step == Entry.Settled) && seats[i].Peer?.isReady == true)
                RefreshNearby(seats[i]);
    }

    // 新角色保持停用，双方从同一出生位置启动。正在模拟的角色才有运动、生命和控制快照。
    internal MotionState SendSpawn(NetworkConnectionToClient recipient, PlayerSync sync, uint observation)
    {
        var state = sync.Actor.Record;
        bool active = sync.HasEntered;
        var spawn = new SpawnActor
        {
            Id = state.Id, Observation = observation, Local = Server.Recipient(sync) == recipient, Active = active,
            Faction = state.Faction, Bot = state.BotIndex, Model = state.Model,
            Motion = active ? sync.SpawnMotion() : new MotionState
            {
                Position = state.Position, Yaw = state.Yaw
            },
            Life = active ? sync.LifeSnapshot() : default, Control = active ? state.Life.Control : default
        };
        recipient.Send(spawn);
        sync.Inventory.SendTo(recipient);
        return spawn.Motion;
    }

    // 先绑定个人或观察者身份，再按是否已入场决定是否激活。
    private void ReceiveSpawn(SpawnActor message)
    {
        if (!battle || actors.ContainsKey(message.Id)) return;
        var actor = battle.SpawnReplica(message.Id, message.Bot, message.Local, message.Faction, message.Model,
            message.Motion.Position, message.Motion.Yaw);
        var sync = Bind(actor, null);
        sync.Observation = message.Observation;
        // Mirror 就绪只表示角色接收端存在，个人数据确认和放行是独立消息。
        if (message.Local && !NetworkClient.ready) NetworkClient.Ready();
        if (!message.Active) return;
        battle.Activate(sync.Actor);
        sync.ReceiveInitial(message.Motion, message.Life, message.Control, waiting: message.Local);
    }

    // 可靠通道保证本人快照排在其余初始包后。只有完整私有库存应用成功才确认。
    internal void InventoryReady(Player actor)
    {
        if (IsServer || released || settledClient || Local?.Actor != actor || !NetworkClient.isConnected) return;
        NetworkClient.Send(new InventoryConfirmed { Room = Room.Id, Revision = Room.Revision, Actor = actor.ActorId });
    }

    // 旧连接、其他角色或重复回执都不能解除等待。首批必须等全部在线成员确认。
    private void Confirmed(NetworkConnectionToClient peer, InventoryConfirmed message)
    {
        var seat = Server.Member(peer);
        if (seat == null || seat.Step != Entry.Syncing || !peer.isReady || message.Room != Room.Id ||
            message.Revision != Room.Revision || message.Actor != seat.Id) return;
        seat.Step = Entry.Confirmed;
        seat.EntryDeadline = 0d;
        if (seat.Initial) return;

        var sync = seat.Sync;
        bool reconnect = sync.HasEntered;
        if (!reconnect && !Server.ContinueOrRevoke(seat)) return;
        if (!reconnect) battle.ActivateLate(sync.Actor);
        battle.World.PrepareObservation();
        // 迟入者在激活时重新选点。按最终位置向双方补齐附近副本，再放行本人。
        RefreshObservers();
        Release(seat);
        // 先放行本人，随后的可靠控制交接才能切回本机驱动。已倒地者仍由主机推进。
        if (reconnect) sync.SetRemoteOwner(peer);
        Server.SyncRoom();
    }

    // 先放行首批，再服务首批载图期间已抵达的补入者，不要求其重复报告载图完成。
    internal void ReleaseInitial()
    {
        foreach (var seat in Server.Seats)
            if (seat.Initial) Release(seat);
        foreach (var seat in Server.Seats)
            if (seat.Step == Entry.Loaded) Attach(seat);
    }

    // 放行后库存归本局实体，断线不再重建清单。
    private void Release(Seat seat)
    {
        seat.Step = Entry.Playing;
        seat.Kit = null;
        seat.Peer.Send(new EnterBattle
        {
            Actor = seat.Id, Initial = seat.Initial, Position = seat.Sync.Actor.transform.position
        });
        if (seat.Exclusions != null) SendExclusion(seat.Id, seat.Exclusions);
        seat.Initial = false;
    }

    // 首批一起激活，补入者只启用本人，重连沿用已有实体。
    private void Enter(EnterBattle message)
    {
        if (released || settledClient || Local == null || Local.Actor.ActorId != message.Actor) return;
        if (Profile.PendingRound != Room.Id || Profile.PendingActor != message.Actor)
        {
            DisconnectReason = "当前档案与入场记录不匹配";
            return;
        }
        if (message.Initial) battle.ActivateInitial();
        else if (!Local.HasEntered)
        {
            Local.Actor.transform.position = message.Position;
            battle.Activate(Local.Actor);
        }
        released = true;
        Entered?.Invoke();
    }

    // 已放行者保留原实体继续受击。未放行者撤销停用的副本，席位仍持有已校验装备。
    internal void Detach(Seat seat)
    {
        var sync = seat.Sync;
        if (sync == null) return;
        sync.Actor.Record.ObservationRadius = 0f;
        if (sync.HasEntered)
        {
            if (sync.Owner != null) sync.SetRemoteOwner(null);
            return;
        }
        Remove(sync);
        seat.Sync = null;
    }

    // 回收离场者的同步与场景实体。
    internal void Remove(PlayerSync sync)
    {
        if (sync == null || IsServer && sync == Local) return;
        if (IsServer) battle.World.Remove(sync.Actor);
        else if (actors.Remove(sync.Actor.ActorId))
        {
            sync.Dispose();
            battle.Remove(sync.Actor);
        }
    }

    // 连接超时与席位载入超时分别处理。
    internal void Tick()
    {
        if (!IsServer && Room.Self == 0 && Time.realtimeSinceStartupAsDouble >= joinDeadline)
            DisconnectReason ??= "加入超时";
        Server?.Tick();
    }

    // 在角色提交动作之后采样。迟帧只发送最新状态，不追发历史包。
    internal void Sample()
    {
        if (!CanPlay) return;
        double now = Time.unscaledTimeAsDouble;
        if (now < nextSample) return;
        nextSample = Math.Max(now, nextSample + sampleInterval);
        if (!IsServer)
        {
            if (Local != null) ActorMessages.Upload(Local);
        }
        else if (Server.HasObservers)
        {
            RefreshObservers();
            foreach (var sync in actors.Values)
                if (sync.HasEntered && sync.Actor.isActiveAndEnabled) Server.Interest.SendMotion(sync);
        }
    }

    // 停止收发后先解除同步端，战场仍持有并负责释放对应的角色。
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Server?.Shutdown();
        if (IsServer) NetworkServer.Shutdown();
        else NetworkClient.Shutdown();
        foreach (var sync in actors.Values) sync.Dispose();
        actors.Clear();
        battle = null;
        if (Transport.active == transport) Transport.active = null;
        if (transport) UnityEngine.Object.Destroy(transport);
        Application.runInBackground = background;
    }

    private struct MapLoadedMessage : NetworkMessage { public Guid Room; public uint Revision; }
    private struct InventoryConfirmed : NetworkMessage { public Guid Room; public uint Revision, Actor; }
    private struct EnterBattle : NetworkMessage { public uint Actor; public bool Initial; public Vector3 Position; }
    private struct SpawnActor : NetworkMessage
    {
        public uint Id, Observation;
        public bool Local, Active;
        public int Faction, Bot;
        public byte Model;
        public MotionState Motion;
        public LifeState Life;
        public ControlState Control;
    }
}
