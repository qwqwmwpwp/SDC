using System;
using System.Collections.Generic;
using Mirror;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 只投影给等候区。入场准备与载图沿用同一份清单，终局后不能再次触发载图。
internal enum MemberStatus : byte { Waiting, Ready, Loading, Playing, Settled, Watching }

internal struct RoomMember
{
    public uint Id;
    public string Name;
    public byte Model;
    public MemberStatus Status;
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
                if (member.Id == Self)
                    return member.Status is MemberStatus.Ready or MemberStatus.Loading or MemberStatus.Playing;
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
internal struct JoinSeat : NetworkMessage { public Guid Key; public uint Resume; public string Name; public byte Model; }
internal struct JoinDenied : NetworkMessage { public string Reason; public Guid Room; public uint Unreleased; }
internal struct LeaveActor : NetworkMessage { public uint Id; }

// 入座时只分配成员编号。Mirror 的就绪表示可以接收战场消息，与玩家点击准备分开。
internal sealed class MatchRoom
{
    internal enum Entry : byte { Waiting, Prepared, Loading, Loaded, Syncing, Confirmed, Playing, Settled }

    internal sealed class Seat
    {
        internal readonly Dictionary<uint, ActorInterest.Subscription> Observed = new();
        internal readonly List<(uint Id, ObservationWindow Window)> Departed = new();
        internal Guid Key;
        internal uint Id;
        internal string Name;
        internal byte Model;
        internal NetworkConnectionToClient Peer;
        internal PlayerSync Sync;
        internal byte[] Exclusions;
        private double deadline;
        internal LoadoutKit Kit { get; private set; }
        internal bool Initial { get; private set; }
        internal Entry Step { get; private set; }
        internal bool TimedOut => deadline > 0 && Time.realtimeSinceStartupAsDouble >= deadline;
        internal bool Ready => Step is not (Entry.Waiting or Entry.Settled);
        internal bool Receiving => Step is Entry.Syncing or Entry.Confirmed or Entry.Playing;

        internal Seat(Entry step = Entry.Waiting) => Step = step;

        // 未放行前保留通过校验的清单。补入者准备成功后直接等待载图。
        internal void Prepare(LoadoutKit kit, bool running = false)
        {
            Kit = kit;
            Step = kit == null ? Entry.Waiting : running ? Entry.Loading : Entry.Prepared;
        }

        // 重连不再参与首批等待，离线期间不计时。
        internal void AwaitMap(bool initial = false)
        {
            Step = Entry.Loading;
            Initial = initial;
            deadline = 0;
        }

        // 只有首次下发本次载图通知才开始计时。其他成员进出房间不续期。
        internal void SendRoom(RoomState message)
        {
            message.Self = Id;
            Peer.Send(message);
            if (Step == Entry.Loading && deadline == 0) deadline = Time.realtimeSinceStartupAsDouble + 60;
        }

        internal void BeginSync()
        {
            Step = Entry.Syncing;
            deadline = Time.realtimeSinceStartupAsDouble + 30;
        }

        // 载图完成只解除当前席位的等待，等队友时不再计时。
        internal bool MapLoaded()
        {
            if (Step != Entry.Loading) return false;
            Step = Entry.Loaded;
            deadline = 0;
            return true;
        }

        internal bool InventoryConfirmed(uint actor)
        {
            if (Step != Entry.Syncing || !Peer.isReady || Id != actor) return false;
            Step = Entry.Confirmed;
            deadline = 0;
            return true;
        }

        // 放行后只使用战场库存，断线时不再凭旧清单重建角色。
        internal void Release()
        {
            Step = Entry.Playing;
            Kit = null;
            Initial = false;
        }

        // 结算可能发生在重连载图或同步期间。停止等待，保留连接供本人领取。
        internal void Settle()
        {
            Step = Entry.Settled;
            Sync = null;
            Exclusions = null;
            deadline = 0;
        }
    }

    private enum Admission { Connected, Offered, Denied }
    private readonly OnlineSession session;
    private readonly Dictionary<NetworkConnectionToClient, (Admission Step, double Deadline)> pending = new();
    // 已放行的存活角色始终占用名额。只有尚未放行的离线席位可以被替换。
    private readonly List<Seat> seats = new();
    private readonly List<Seat> absent = new();
    // 终局只保留原档案对应的参战编号。即使席位已被回收，仍能按编号向战局索取同一份战果。
    private readonly Dictionary<Guid, uint> completed = new();
    private readonly int minimumDistance;
    internal readonly ActorInterest Interest;
    private RoomState state;
    private int Online => seats.Count;
    internal bool CanLaunch => !state.Running && seats.TrueForAll(seat => seat.Ready);
    internal bool HasObservers => seats.Exists(seat => seat.Peer?.isReady == true);

    internal IReadOnlyList<Seat> Seats => seats;
    internal bool WaitingForMaps => seats.Exists(s => s.Initial && s.Step == Entry.Loading);
    internal bool WaitingForData => seats.Exists(s => s.Initial && s.Step != Entry.Confirmed);

    // 只在本局未结束或当前连接仍在场时按角色查找。已离线的最终结果按档案身份补发。
    internal Seat FindSeat(uint actor)
    {
        foreach (var seat in seats)
            if (seat.Id == actor) return seat;
        foreach (var seat in absent)
            if (seat.Id == actor) return seat;
        return null;
    }

    internal void Retire(Seat seat)
    {
        if (seat.Id != state.Self) completed[seat.Key] = seat.Id;
        absent.Remove(seat);
        seat.Settle();
    }

    // 同一席位可能先后绑定不同连接，迟到的确认必须属于当前这次连接。
    internal Seat Member(NetworkConnectionToClient peer) =>
        peer?.authenticationData is Seat seat && seat.Peer == peer &&
        (seat.Sync == null || seat.Sync.Session == session) ? seat : null;

    // 两种回执都必须来自当前连接与本局锁定的房间版本。
    internal Seat Entering(NetworkConnectionToClient peer, Guid room, uint revision) =>
        state.Running && room == state.Id && revision == state.Revision ? Member(peer) : null;

    // 上行战斗操作只由已获放行的本人发起。Mirror 就绪只代表可接收战场更新。
    internal PlayerSync OwnedBy(NetworkConnectionToClient peer, uint? id = null)
    {
        var seat = Member(peer);
        if (seat == null || seat.Step != Entry.Playing || !peer.isReady || !session.Playing(seat.Id) ||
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
        minimumDistance = BattleRange.CombatDistance(session.Profile.Role.ManifestCatalog);
        Interest = new ActorInterest(seats, minimumDistance);
        state = new RoomState
        {
            Id = Guid.NewGuid(), Self = session.NextId(), Mode = mode, Limit = limit, AllowLate = late, Revision = 1,
            Scene = scene, ViewDistance = BattleRange.ClampView(viewDistance, minimumDistance)
        };
        seats.Add(new Seat(Entry.Prepared) { Id = state.Self, Name = session.Profile.Name, Model = session.Profile.Model });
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
        for (int i = seats.Count - 1; i >= 0; i--)
        {
            var seat = seats[i];
            if (seat.Peer == null || seat.Step is Entry.Playing or Entry.Settled) continue;
            if (!ContinueOrRevoke(seat) || !seat.TimedOut) continue;
            if (session.Participant(seat.Id) == null) Revoke(seat, "载图或装备同步超时，本次未入场");
            else seat.Peer.Disconnect(); // 已放行者的原角色和档案锁必须保留。
        }
    }

    // 确认包和载图包都可能在关门当帧先于 Tick 到达。重连原角色不受补入截止限制。
    internal bool ContinueOrRevoke(Seat seat)
    {
        if (session.Accepting || session.Participant(seat.Id) != null) return true;
        Revoke(seat, "已停止补入，本次未入场");
        return false;
    }

    // 只处理尚未放行的连接。先撤掉未激活副本，再向本人回执，避免误判成参战中断线。
    private void Revoke(Seat seat, string reason)
    {
        seats.Remove(seat);
        session.Detach(seat);
        Reject(seat.Peer, reason, seat.Id);
        SyncRoom();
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
    private void Reject(NetworkConnectionToClient peer, string reason, uint unreleased = 0)
    {
        peer.Send(new JoinDenied { Reason = reason, Room = state.Id, Unreleased = unreleased });
        peer.authenticationData = null;
        // 已入座的撤销请求可能与载图/库存回执交错。先解除席位，令在途回执无效；
        // 若在回执抵达前清掉 Mirror 认证，连接会在撤销通知发出前被框架关闭。
        if (unreleased == 0) peer.isAuthenticated = false;
        pending[peer] = (Admission.Denied, Time.realtimeSinceStartupAsDouble + 1d);
    }

    // 先尝试补发结算和恢复原席位，再按容量决定能否接纳新人。
    private void Admit(NetworkConnectionToClient peer, JoinSeat request)
    {
        if (!pending.TryGetValue(peer, out var invite) || invite.Step != Admission.Offered) return;
        if (request.Key == Guid.Empty || !LocalProfile.ValidName(request.Name) || !session.Profile.Assets.ValidModel(request.Model))
        {
            Reject(peer, "玩家信息无效");
            return;
        }
        Guid key = request.Key;
        if (key == session.Profile.PlayerKey || Connected(key))
        {
            Reject(peer, "此档案已连接本房间");
            return;
        }
        if (completed.TryGetValue(key, out uint actor))
        {
            if (request.Resume != actor) { Reject(peer, "本局已经结算，不能重复入场"); return; }
            // 补领不占用参战名额，没有载图或观战资格，仅能确认本人的结果。
            Authorize(peer, new Seat(Entry.Settled) { Id = actor, Key = key });
            var room = state;
            room.Self = actor;
            room.Members = Array.Empty<RoomMember>();
            peer.Send(room);
            session.DeliverResult(peer, actor);
            return;
        }
        var seat = absent.Find(s => s.Key == key);
        if (request.Resume != 0 && request.Resume != seat?.Id)
        {
            Reject(peer, "原出战席位已回收，本次未入场",
                session.Participant(request.Resume) == null ? request.Resume : 0);
            return;
        }
        if (Online >= state.Limit) { Reject(peer, "房间已满"); return; }
        bool deployed = seat != null && session.Participant(seat.Id) != null;
        if (deployed && request.Resume == 0)
        {
            Reject(peer, "原出战记录不可用，不能重复入场");
            return;
        }
        if (!session.Accepting && !deployed)
        {
            if (seat != null) absent.Remove(seat);
            Reject(peer, "本局已停止入场", request.Resume);
            return;
        }
        if (seat == null)
        {
            if (state.Running && !state.AllowLate)
            {
                Reject(peer, "对局已经开始，仅允许原成员重连");
                return;
            }
            if (Online + absent.Count >= state.Limit)
            {
                var oldest = absent.Find(s => session.Participant(s.Id) == null);
                if (oldest == null) { Reject(peer, "房间已满，正在为断线玩家保留席位"); return; }
                absent.Remove(oldest);
                if (oldest.Sync != null) session.Remove(oldest.Sync);
            }
            seat = new Seat { Key = key, Id = session.NextId(), Name = request.Name, Model = request.Model };
        }
        else
        {
            absent.Remove(seat);
            // 未收到载图通知就断开时，本机档案未锁定，旧清单不能覆盖后来的整备。
            if (request.Resume == 0)
            {
                seat.Prepare(null);
                seat.Name = request.Name;
                seat.Model = request.Model;
            }
        }

        Authorize(peer, seat);
        seats.Add(seat);
        if (seat.Ready) seats.Sort((a, b) => a.Id.CompareTo(b.Id));
        SyncRoom();
    }

    // 只补收结果的连接不在 seats 中，但同一档案同样不能同时建立两次连接。
    private bool Connected(Guid key)
    {
        foreach (var peer in NetworkServer.connections.Values)
            if (Member(peer)?.Key == key) return true;
        return false;
    }

    private void Authorize(NetworkConnectionToClient peer, Seat seat)
    {
        pending.Remove(peer);
        peer.authenticationData = seat;
        peer.isAuthenticated = true;
        seat.Peer = peer;
    }

    // 脱离首批等待，按实际入场状态保存装备或角色。
    private void Left(NetworkConnectionToClient peer)
    {
        if (pending.Remove(peer) || peer.authenticationData is not Seat seat || seat.Peer != peer) return;
        bool joined = seats.Remove(seat);
        seat.Observed.Clear();
        seat.Departed.Clear();
        seat.Peer = null;
        if (seat.Step == Entry.Settled)
        {
            if (joined)
            {
                session.RemoveViewer(seat.Id);
                SyncRoom();
            }
            return;
        }
        if (state.Running && seat.Ready)
        {
            seat.AwaitMap();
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
        viewDistance = BattleRange.ClampView(viewDistance, minimumDistance);
        if (state.Mode == mode && state.Limit == limit && state.AllowLate == late &&
            state.Scene == scene && state.ViewDistance == viewDistance) return;
        state.Scene = scene;
        state.ViewDistance = viewDistance;
        state.Mode = mode;
        state.Limit = limit;
        state.AllowLate = late;
        ++state.Revision;
        foreach (var seat in seats)
            if (seat.Id != state.Self) seat.Prepare(null);
        SyncRoom();
    }

    // 按当前地图和角色配置校验整备清单。
    private void Prepare(NetworkConnectionToClient peer, PrepareSeat request)
    {
        var seat = Member(peer);
        if (seat == null || seat.Step == Entry.Settled ||
            state.Running && seat.Ready || !ContinueOrRevoke(seat)) return;
        if (request.Revision != state.Revision || !session.Profile.Assets.ValidModel(request.Model))
        {
            peer.Send(new RoomNotice { Text = "房间配置已变更，请重新准备" });
            return;
        }
        bool wasReady = seat.Ready;
        LoadoutKit kit = null;
        if (request.Equipment != null &&
            !session.Profile.Assets.PrepareKit(request.Equipment, out kit, out string error))
            peer.Send(new RoomNotice { Text = error });
        seat.Prepare(kit, state.Running);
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
            foreach (var seat in seats)
                seat.AwaitMap(seat.Id != state.Self);
        if (phase == RoomPhase.Playing) seats[0].Release();
        state.Phase = phase;
        SyncRoom(phase == RoomPhase.Playing);
    }

    internal void Publish()
    {
        if (state.Running || seats[0].Model == session.Profile.Model) return;
        seats[0].Model = session.Profile.Model;
        SyncRoom();
    }

    // 终局与观战信息只读取战场记录。断线后已恢复席位但仍在同步的玩家显示为载入中。
    private MemberStatus Project(Seat seat)
    {
        var member = session.Participant(seat.Id);
        if (member != null && !member.Playing)
            return member.Watching == 0 ? MemberStatus.Settled : MemberStatus.Watching;
        return seat.Step switch
        {
            Entry.Waiting => MemberStatus.Waiting,
            Entry.Prepared => MemberStatus.Ready,
            Entry.Playing => MemberStatus.Playing,
            _ => MemberStatus.Loading
        };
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
                Id = seat.Id, Name = seat.Name, Model = seat.Model, Status = Project(seat)
            };
        }
        session.SetRoom(state);
        foreach (var seat in seats)
            if (seat.Peer != null && (includePlaying || !seat.Peer.isReady)) seat.SendRoom(state);
    }
}
