using System;
using System.Collections;
using System.Collections.Generic;
using kcp2k;
using Mirror;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.SceneManagement;

// 每一局只维护一组角色。房主直接参与主机模拟，只有加入者经 KCP 收发消息。
[DisallowMultipleComponent, DefaultExecutionOrder(20)]
public sealed class MatchSession : MonoBehaviour
{
    [SerializeField] private LobbyAssets lobby;
    [SerializeField] private GameObject lobbyCamera;
    [SerializeField] private string defaultMap = "SampleScene";
    [SerializeField, Range(2, 32)] private int maxPlayers = 8;
    [SerializeField, Range(10, 50)] private int motionRate = 25;

    internal enum Mode : byte { Offline, Coop, Versus, Mixed }
    internal const int Protocol = 4;
    internal const double JoinTimeout = 12d;
    private static MatchSession active;
    private static readonly Dictionary<uint, Player> roster = new();
    private readonly Dictionary<Guid, Guid> returnKeys = new();
    private MatchPanel panel;
    private Battlefield battle;
    private string battleScene;
    private AsyncOperation loading;
    private bool returning;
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
    internal string MapScene => Room.Scene ?? defaultMap;
    internal string Map => Battlefield.MapName(MapScene);
    internal bool MapLoaded => battle && !returning;
    internal static bool IsOnline => active && (active.isClient || active.Server != null);
    internal static bool IsServer => !active || !active.isClient;
    internal static Player Local { get; private set; }
    internal static bool MenuOpen => active && active.panel?.Visible == true;
    internal static Dictionary<uint, Player>.ValueCollection Players => roster.Values;
    internal static Player Find(uint id) => roster.TryGetValue(id, out var player) ? player : null;
    internal static Player OwnedBy(NetworkConnectionToClient peer) =>
        peer?.authenticationData is MatchRoom.Seat seat && seat.Peer == peer && peer.isReady && seat.Actor &&
        seat.Actor.Owner == peer ? seat.Actor : null;
    internal uint NextId() => ++nextId;
    internal bool HasKey(Guid room) => returnKeys.ContainsKey(room);

#if UNITY_EDITOR
    // 直接从地图按 Play 时保留当前场景，补载大厅服务并直接开始单机调试。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartFromMap()
    {
        if (SceneManager.sceneCount == 1 && Battlefield.Find(SceneManager.GetActiveScene()))
            SceneManager.LoadSceneAsync("Lobby", LoadSceneMode.Additive);
    }
#endif

    // 大厅在对局期间保留连接、档案和输入系统，地图不再重复创建它们。
    private void Start()
    {
        if (active || !lobby || !lobby.standard || !lobby.rabbit || !lobbyCamera)
        {
            Debug.LogError("大厅需要唯一的对局入口、角色预制体和大厅相机。", this);
            enabled = false;
            return;
        }
        active = this;
        background = Application.runInBackground;
        var preview = Battlefield.Find(SceneManager.GetActiveScene());
        if (preview) defaultMap = preview.gameObject.scene.name;
        Profile = new LocalProfile(lobby, transform, preview ? preview.DefaultModel : (byte)0);
        Discovery = gameObject.AddComponent<MatchDiscovery>();
        Discovery.Initialize(this);
        panel = new MatchPanel(this, lobby);
        lobbyCamera.SetActive(!preview);
        panel.Home();
        if (preview) Solo();
    }

    internal bool PrepareKit(byte model, byte[] data, out LoadoutKit kit, out string error) =>
        LoadoutKit.TryPrepare(lobby.Model(model).GetComponent<CharacterEquipment>().Role, data, out kit, out error);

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
        if (IsOnline || battleScene != null) return;
        if (!Battlefield.Available(MapScene)) { Notify("未找到默认战场，请检查构建场景"); return; }
        if (!PrepareLocalKit(out var kit)) return;
        LoadMap(kit);
    }

    private void Setup(ushort port)
    {
        Application.runInBackground = true;
        if (!transport) transport = gameObject.AddComponent<KcpTransport>();
        transport.Port = port;
        Transport.active = transport;
    }

    internal void Host(Mode mode, ushort port, int limit, bool late, string scene)
    {
        if (IsOnline || battleScene != null) return;
        if (!Battlefield.Available(scene)) { Notify("所选地图不可用"); return; }
        try
        {
            Setup(port);
            NetworkServer.Listen(MaxPlayers);
            Server = new MatchRoom(this, mode, limit, late, scene);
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
        if (IsOnline || battleScene != null) return;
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

    // 先协商协议，战场由房间指定，直连与列表加入使用同一条路径。
    private void Connected()
    {
        NetworkClient.connection.isAuthenticated = true;
        NetworkClient.Send(new JoinMatch { Version = Protocol });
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
        if (entered) returnKeys[state.Id] = seatKey;
        if (isClient && !Battlefield.Available(state.Scene))
        {
            disconnect = "本机缺少房间指定的地图";
            return;
        }
        // 未准备的中途加入者仍停在房间。重连席位和本次已准备的成员自动进入载入流程。
        if (state.Running && state.Prepared && battleScene == null) LoadMap(null);
        else if (entered) panel.Waiting();
        else panel.RoomChanged();
    }

    internal void Ready(bool value)
    {
        if (!isClient || Room.Self == 0 || battleScene != null) return;
        byte[] data = null;
        if (value && !Profile.TryGetEquipment(out data, out string error)) { Notify(error); return; }
        NetworkClient.Send(new PrepareSeat { Revision = Room.Revision, Model = Profile.Model, Equipment = data });
    }

    internal void Notify(string text) => panel.Notify(text);

    // 地图独立加载。切换时大厅仍能处理网络消息和取消请求。
    private void LoadMap(LoadoutKit offline)
    {
        battleScene = MapScene;
        panel.Loading("正在载入 " + Map, Leave);
        Scene scene = SceneManager.GetSceneByName(battleScene);
        if (scene.isLoaded) { MapReady(scene, offline); return; }
        try
        {
            loading = SceneManager.LoadSceneAsync(battleScene, LoadSceneMode.Additive);
        }
        catch (Exception error) { Debug.LogWarning(error.Message, this); }
        if (loading == null) { Exit("地图载入失败"); return; }
        loading.completed += operation =>
        {
            if (active != this || loading != operation) return;
            loading = null;
            var loaded = SceneManager.GetSceneByName(battleScene);
            // 取消时地图也会短暂激活，不能让两台相机和两个声音监听器同时工作。
            if (loaded.isLoaded) lobbyCamera.SetActive(false);
            if (!returning) MapReady(loaded, offline);
        };
    }

    // 只有场景、模板和观察者均可用，才允许主机向本机发送出生和库存快照。
    private void MapReady(Scene scene, LoadoutKit offline)
    {
        battle = Battlefield.Find(scene);
        // 编辑器直接从战场启动时它已经是活动场景，重复设为活动场景会返回 false。
        if (!battle || !battle.Initialize(Profile.Sensitivity) ||
            (SceneManager.GetActiveScene() != scene && !SceneManager.SetActiveScene(scene)))
        {
            Exit("地图缺少可用的战场入口");
            return;
        }
        if (offline != null)
        {
            SpawnHuman(NextId(), Mode.Offline, null, Profile.Model, offline);
            StartBattle(Mode.Offline);
            return;
        }
        panel.Loading("正在等待其他玩家载入 " + Map, Leave);
        if (isClient && NetworkClient.isConnected)
            NetworkClient.Send(new MapLoadedMessage { Room = Room.Id, Revision = Room.Revision });
    }

    internal void StartBattle(Mode mode)
    {
        if (mode != Mode.Versus)
            for (int i = 0; i < battle.Enemies.Length; ++i)
            {
                var enemy = battle.Enemies[i].transform;
                Spawn(NextId(), i, false, 2, enemy.position, enemy.rotation, null, 0, null);
            }
        panel.EnterGame();
    }

    internal Player SpawnHuman(uint id, Mode mode, NetworkConnectionToClient owner, byte model, LoadoutKit kit)
    {
        int faction = mode is Mode.Versus or Mode.Mixed ? (int)id + 2 : 1;
        return Spawn(id, -1, owner == null, faction, battle.StartPosition(owner == null),
            battle.StartRotation, owner, model, kit);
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
        if (!MapLoaded || !isClient) return;
        var p = Spawn(message.Id, message.Bot, message.Local, message.Faction, message.Motion.Position,
            Quaternion.Euler(0f, message.Motion.Yaw, 0f), null, message.Model, null);
        p.ReceiveInitial(message.Motion, message.Life, message.Control);
        if (message.Local) { NetworkClient.Ready(); panel.EnterGame(); }
    }

    // 模板保持停用。身份、库存及输入在首次 Awake 之前准备完，激活后再绑定场景观察者。
    private Player Spawn(uint id, int bot, bool local, int faction, Vector3 position, Quaternion rotation,
        NetworkConnectionToClient owner, byte model, LoadoutKit kit)
    {
        var actor = battle.Create(bot, model, lobby.Model(model), position, rotation);
        actor.name += " #" + id;
        actor.Configure(id, bot, local, faction, owner, model);
        roster.Add(id, actor);
        if (local) Local = actor;
        battle.Activate(actor, kit);
        return actor;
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

    internal void Leave() => Exit(null);

    // 先释放网络与角色，再撤场。载入操作不可取消，需等原操作完成后卸载同一张地图。
    private void Exit(string reason)
    {
        if (returning) return;
        returning = true;
        bool online = IsOnline;
        StopSession();
        StartCoroutine(ReturnToLobby(online, reason));
    }

    private IEnumerator ReturnToLobby(bool online, string reason)
    {
        if (battleScene != null)
        {
            panel.Loading("正在返回大厅…");
            if (loading != null) yield return loading;
            SceneManager.SetActiveScene(gameObject.scene);
            var scene = SceneManager.GetSceneByName(battleScene);
            if (scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
            battleScene = null;
            lobbyCamera.SetActive(true);
        }
        returning = false;
        if (online) panel.Browse();
        else panel.Home();
        if (!string.IsNullOrEmpty(reason)) Notify(reason);
    }

    // 入座后可以长时间整备。握手超时只计算尚未进入房间的阶段。
    private void Update()
    {
        if (isClient && Room.Self == 0 && !Local && Time.realtimeSinceStartupAsDouble >= joinDeadline)
            disconnect ??= "加入超时";
        if (disconnect != null)
        {
            Exit(disconnect);
            return;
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
        if (Local && battle) battle.BindView(null);
        battle = null;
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
