using System;
using System.Collections.Generic;
using kcp2k;
using Mirror;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 每一局只维护一组角色。房主直接参与主机模拟，只有加入者经 KCP 收发消息。
[DisallowMultipleComponent, DefaultExecutionOrder(20)]
public sealed class MatchSession : MonoBehaviour
{
    [SerializeField] private Player playerTemplate;
    [SerializeField] private EnemyInputPipeline[] enemyTemplates;
    [SerializeField] private ShoulderCameraRig cameraRig;
    [SerializeField] private LocalHealthHud healthHud;
    [SerializeField] private LocalWeaponHud weaponHud;
    [SerializeField, Range(2, 32)] private int maxPlayers = 8;
    [SerializeField, Range(10, 50)] private int motionRate = 25;

    internal enum Mode : byte { Offline, Coop, Versus, Mixed }
    [SerializeField] private LobbyAssets lobby;
    [SerializeField] private byte sceneModel;
    internal const int Protocol = 3;
    internal const double JoinTimeout = 12d;
    private static MatchSession active;
    private static readonly Dictionary<uint, Player> roster = new();
    private readonly Dictionary<Guid, Guid> returnKeys = new();
    private MatchPanel panel;
    private KcpTransport transport;
    private Guid seatKey;
    private uint nextId;
    private bool isClient, background;
    private double nextSample, joinDeadline;
    private string disconnect;

    internal LocalProfile Profile { get; private set; }
    internal MatchDiscovery Discovery { get; private set; }
    internal MatchRoom Server { get; private set; }
    internal RoomState Room { get; private set; }
    internal int MaxPlayers => Mathf.Clamp(maxPlayers, 2, 32);
    internal ushort Port => transport ? transport.Port : (ushort)7777;
    internal string Map => gameObject.scene.name switch
    {
        "SampleScene" => "训练场",
        "SampleScene_照小兔" => "训练场 · 照小兔",
        "Factory_Buildings" => "工厂",
        _ => gameObject.scene.name
    };
    internal static bool IsOnline => active && (active.isClient || active.Server != null);
    internal static bool IsServer => !active || !active.isClient;
    internal static Player Local { get; private set; }
    internal static bool MenuOpen => active && active.panel?.Visible == true;
    internal static Dictionary<uint, Player>.ValueCollection Players => roster.Values;
    internal static Player Find(uint id) => roster.TryGetValue(id, out var player) ? player : null;
    internal static Player OwnedBy(NetworkConnectionToClient peer) =>
        peer?.authenticationData is MatchRoom.Seat seat && seat.Peer == peer && seat.Actor &&
        seat.Actor.Owner == peer ? seat.Actor : null;
    internal uint NextId() => ++nextId;
    internal bool HasKey(Guid room) => returnKeys.ContainsKey(room);

    // 首屏只创建独立整备数据与界面。没有进入对局前不启用角色、镜头控制或 AI。
    private void Start()
    {
        if (active || !playerTemplate || !cameraRig || !weaponHud || !healthHud || !lobby ||
            playerTemplate.gameObject.activeSelf || Array.Exists(enemyTemplates, t => !t || t.gameObject.activeSelf))
        {
            Debug.LogError("对局需要唯一入口、停用的角色模板、大厅资源和场景镜头与 HUD。", this);
            enabled = false;
            return;
        }
        active = this;
        background = Application.runInBackground;
        Profile = new LocalProfile(playerTemplate.GetComponent<CharacterEquipment>().Role, lobby, transform, cameraRig, sceneModel);
        Discovery = gameObject.AddComponent<MatchDiscovery>();
        Discovery.Initialize(this);
        panel = new MatchPanel(this, lobby);
        panel.Home();
    }

    private Player Template(byte model) => model == sceneModel ? playerTemplate : lobby.Model(model);

    internal bool PrepareKit(byte model, byte[] data, out LoadoutKit kit, out string error) =>
        LoadoutKit.TryPrepare(Template(model).GetComponent<CharacterEquipment>().Role, data, out kit, out error);

    internal bool PrepareLocalKit(out LoadoutKit kit)
    {
        kit = null;
        if (Profile.TryGetEquipment(out var data, out string error) &&
            PrepareKit(Profile.Model, data, out kit, out error)) return true;
        Notify(error);
        return false;
    }

    internal void Solo()
    {
        if (IsOnline || Local || !PrepareLocalKit(out var kit)) return;
        SpawnHuman(NextId(), Mode.Offline, null, Profile.Model, kit);
        StartBattle(Mode.Offline);
    }

    private void Setup(ushort port)
    {
        Application.runInBackground = true;
        if (!transport) transport = gameObject.AddComponent<KcpTransport>();
        transport.Port = port;
        Transport.active = transport;
    }

    internal void Host(Mode mode, ushort port, int limit, bool late)
    {
        if (IsOnline || Local) return;
        try
        {
            Setup(port);
            NetworkServer.Listen(MaxPlayers);
            Server = new MatchRoom(this, mode, limit, late);
            ActorMessages.RegisterServer();
            InventoryNetwork.RegisterServer();
            CombatNetwork.RegisterServer();
            panel.Waiting();
            Discovery.Advertise(transport);
        }
        catch (Exception error)
        {
            Debug.LogWarning(error.Message);
            StopSession();
            panel.Home();
            Notify("创建失败，请检查端口是否已被占用");
        }
    }

    internal void Join(string address, ushort port)
    {
        if (IsOnline || Local) return;
        isClient = true;
        panel.Connecting();
        try
        {
            Setup(port);
            joinDeadline = Time.realtimeSinceStartupAsDouble + JoinTimeout;
            NetworkClient.OnConnectedEvent += Connected;
            NetworkClient.OnDisconnectedEvent += () => disconnect ??= "连接已断开";
            NetworkClient.OnErrorEvent += (error, _) => disconnect ??= "连接失败  " + error;
            NetworkClient.RegisterHandler<JoinDenied>(m => disconnect = m.Reason);
            NetworkClient.RegisterHandler<RoomOffer>(RequestSeat);
            NetworkClient.RegisterHandler<RoomState>(SetRoom);
            NetworkClient.RegisterHandler<RoomNotice>(m => Notify(m.Text));
            NetworkClient.RegisterHandler<SpawnActor>(ReceiveSpawn);
            NetworkClient.RegisterHandler<LeaveActor>(m => Remove(Find(m.Id)));
            ActorMessages.RegisterClient();
            InventoryNetwork.RegisterClient();
            CombatNetwork.RegisterClient();
            NetworkClient.Connect(address);
        }
        catch (Exception error)
        {
            Debug.LogWarning(error.Message);
            disconnect = "无法连接，请检查地址和端口";
        }
    }

    // 先协商场景和协议，主机确认后才接受对局操作。
    private void Connected()
    {
        NetworkClient.connection.isAuthenticated = true;
        NetworkClient.Send(new JoinMatch { Version = Protocol, Scene = gameObject.scene.name });
    }

    private void RequestSeat(RoomOffer offer)
    {
        if (!returnKeys.TryGetValue(offer.Room, out seatKey)) seatKey = Guid.NewGuid();
        NetworkClient.Send(new JoinSeat { Key = seatKey, Name = Profile.Name, Model = Profile.Model });
    }

    internal void SetRoom(RoomState state)
    {
        bool entered = isClient && Room.Self == 0;
        Room = state;
        // 收到入座确认再保留重连凭据。重连时角色快照已先到达。
        if (entered) returnKeys[state.Id] = seatKey;
        if (entered && !Local) panel.Waiting();
        else panel.RoomChanged();
    }

    internal void Ready(bool value)
    {
        if (!isClient || Room.Self == 0 || Local) return;
        byte[] data = null;
        if (value && !Profile.TryGetEquipment(out data, out string error)) { Notify(error); return; }
        NetworkClient.Send(new PrepareSeat { Revision = Room.Revision, Model = Profile.Model, Equipment = data });
    }

    internal void Notify(string text) => panel.Notify(text);

    internal void StartBattle(Mode mode)
    {
        if (mode != Mode.Versus)
            for (int i = 0; i < enemyTemplates.Length; ++i)
            {
                var enemy = enemyTemplates[i].transform;
                Spawn(NextId(), i, false, 2, enemy.position, enemy.rotation, null, 0, null);
            }
        panel.EnterGame();
    }

    internal Player SpawnHuman(uint id, Mode mode, NetworkConnectionToClient owner, byte model, LoadoutKit kit)
    {
        int faction = mode is Mode.Versus or Mode.Mixed ? (int)id + 2 : 1;
        Transform origin = playerTemplate.transform;
        Vector3 position = owner == null ? origin.position : FindSpawn(origin);
        return Spawn(id, -1, owner == null, faction, position, origin.rotation, owner, model, kit);
    }

    // 从出生点附近向外寻找有地面、站得下且没有其他角色占用的位置。
    private static Vector3 FindSpawn(Transform origin)
    {
        Physics.SyncTransforms();
        for (int ring = 1; ring <= 5; ++ring)
        for (int step = 0; step < ring * 8; ++step)
        {
            var point = origin.position + Quaternion.Euler(0f, 45f * step / ring, 0f) * origin.right * (1.6f * ring);
            if (!Physics.Raycast(point + Vector3.up, Vector3.down, out var floor, 2f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore) || floor.normal.y < 0.7f) continue;
            point = floor.point + Vector3.up * 0.01f;
            if (!Physics.CheckCapsule(point + Vector3.up * 0.38f, point + Vector3.up * 1.5f, 0.35f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return point;
        }
        return origin.position;
    }

    // 等待期间不接收其他人的战场事件。成员开始参与本局时才收齐初始状态，本人最后生成。
    internal void Attach(NetworkConnectionToClient peer, Player entrant)
    {
        foreach (var player in Players)
            if (player != entrant) SendSpawn(peer, player);
        SendSpawn(peer, entrant);
        NetworkServer.SetClientReady(peer);
    }

    internal void SendSpawn(NetworkConnectionToClient recipient, Player player)
    {
        recipient.Send(new SpawnActor
        {
            Id = player.NetId, Local = player.Owner == recipient, Faction = player.Faction, Bot = player.BotIndex,
            Model = player.Model, Motion = player.CaptureMotion(), Life = player.LifeSnapshot(), Control = player.ControlSnapshot()
        });
        player.Inventory.SendTo(recipient);
    }

    private void ReceiveSpawn(SpawnActor message)
    {
        var p = Spawn(message.Id, message.Bot, message.Local, message.Faction, message.Motion.Position,
            Quaternion.Euler(0f, message.Motion.Yaw, 0f), null, message.Model, null);
        p.ReceiveInitial(message.Motion, message.Life, message.Control);
        if (message.Local) { NetworkClient.Ready(); panel.EnterGame(); }
    }

    // 模板保持停用。身份、库存及输入在首次 Awake 之前准备完，激活后再绑定场景观察者。
    private Player Spawn(uint id, int bot, bool local, int faction, Vector3 position, Quaternion rotation,
        NetworkConnectionToClient owner, byte model, LoadoutKit kit)
    {
        Player source = bot < 0 ? Template(model) : enemyTemplates[bot].GetComponent<Player>();
        // 可选角色预制体自身处于启用状态，先在停用模板下完成接线，防止 Awake 抢先运行。
        Player actor = Instantiate(source, position, rotation, playerTemplate.transform);
        actor.gameObject.SetActive(false);
        actor.transform.SetParent(null, true);
        actor.name = source.name + " #" + id;
        actor.Configure(id, bot, local, faction, owner, model);
        roster.Add(id, actor);
        if (local) Local = actor;
        if (actor.TryGetComponent(out PlayerInputPipeline input))
        {
            input.enabled = local;
            if (local) input.Bind(cameraRig);
        }
        if (actor.TryGetComponent(out EnemyInputPipeline ai)) ai.enabled = IsServer && bot >= 0;
        if (actor.TryGetComponent(out LocalRoleBackpack backpack)) backpack.enabled = local;
        if (!local)
        {
            var ui = actor.GetComponentInChildren<LoadoutTemplateUI>(true);
            if (ui) ui.gameObject.SetActive(false);
        }
        actor.Inventory = new InventorySession(actor, kit);
        actor.gameObject.SetActive(true);
        if (local) BindView(actor);
        return actor;
    }

    private void BindView(Player player)
    {
        cameraRig.Bind(player);
        healthHud.Bind(player);
        weaponHud.Bind(player);
    }

    internal void Remove(Player player)
    {
        if (!player || player.IsLocal) return;
        roster.Remove(player.NetId);
        Despawn(player);
    }

    private static void Despawn(Player player)
    {
        player.ReleaseNetwork();
        player.gameObject.SetActive(false);
        Destroy(player.gameObject);
    }

    internal void Leave()
    {
        bool online = IsOnline;
        StopSession();
        if (online) panel.Browse();
        else panel.Home();
    }

    // 入座后可以长时间整备。握手超时只计算尚未进入房间的阶段。
    private void Update()
    {
        if (isClient && Room.Self == 0 && !Local && Time.realtimeSinceStartupAsDouble >= joinDeadline)
            disconnect ??= "加入超时";
        if (disconnect != null)
        {
            string reason = disconnect;
            Leave();
            Notify(reason);
        }
        panel.Tick();
        Server?.Tick();
        if (!IsServer) return;
        foreach (var actor in Players)
        {
            actor.RemoteCombat?.TickReload();
            if (actor.Inventory is { IsOpen: true } inventory) inventory.CheckAccess();
        }
    }

    // 快照取本轮动作、姿态与物理结果，过慢的帧只发送一次最新值。
    private void LateUpdate()
    {
        Profile.Flush();
        if (!IsOnline || !Local) return;
        double now = Time.unscaledTimeAsDouble;
        if (now < nextSample) return;
        nextSample = Math.Max(now, nextSample + 1d / motionRate);
        if (isClient) ActorMessages.Upload(Local);
        else if (Server.HasObservers)
            foreach (var actor in Players) ActorMessages.Broadcast(actor);
    }

    private void StopSession()
    {
        if (Discovery) Discovery.StopDiscovery();
        Server?.Shutdown();
        if (isClient) NetworkClient.Shutdown();
        else if (transport && Transport.active == transport) NetworkServer.Shutdown();
        if (Local && cameraRig && healthHud && weaponHud) BindView(null);
        Local = null;
        foreach (var actor in Players)
            if (actor) Despawn(actor);
        Server = null;
        Room = default;
        roster.Clear();
        InventoryGround.Clear();
        if (Transport.active == transport) Transport.active = null;
        nextId = 0;
        nextSample = 0d;
        disconnect = null;
        isClient = false;
        Application.runInBackground = background;
    }

    private void OnDisable()
    {
        if (active != this) return;
        panel?.Dispose();
        StopSession();
        Profile?.Dispose();
        active = null;
    }

    // 初始包不依赖不可靠运动包到达顺序，晚加入也能直接看到已击倒或死亡的角色。
    private struct SpawnActor : NetworkMessage
    {
        public uint Id;
        public bool Local;
        public int Faction, Bot;
        public byte Model;
        public MotionState Motion;
        public LifeState Life;
        public ControlState Control;
    }
}
