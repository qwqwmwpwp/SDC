using System;
using System.Collections;
using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.SceneManagement;

// 大厅常驻，协调档案、菜单与地图生命周期。只有联机才建立连接与角色同步。
[DisallowMultipleComponent, DefaultExecutionOrder(20)]
public sealed class MatchSession : MonoBehaviour
{
    [SerializeField] private LobbyAssets lobby;
    [SerializeField] private LobbyCanvas lobbyCanvas;
    [SerializeField] private GameObject lobbyCamera;
    [SerializeField] private EnemyInputPipeline enemyPrefab;
    [SerializeField] private string defaultMap = "SampleScene";
    [SerializeField, Range(2, 32)] private int maxPlayers = 8;
    [SerializeField, Range(10, 50)] private int motionRate = 25;

    private static MatchSession active;
    private readonly Dictionary<Guid, (Guid Key, bool Deployed)> returnKeys = new();
    private MatchPanel panel;
    private Battlefield battle;
    private MatchDiscovery discovery;
    private OnlineSession online;
    private string battleScene;
    private AsyncOperation loading;
    private bool returning;
    private LoadoutKit localKit;
    private RoomPhase offlinePhase;
    private RoomPhase Phase => online?.Room.Phase ?? offlinePhase;

    internal LocalProfile Profile { get; private set; }
    internal MatchRoom Server => online?.Server;
    internal RoomState Room => online?.Room ?? default;
    internal bool IsOnline => online != null;
    internal Player Local => battle ? battle.Local : null;
    internal BattleUI BattleUI => battle ? battle.battleUI : null;
    internal int MaxPlayers => Mathf.Clamp(maxPlayers, 2, 32);
    internal ushort Port => online?.Port ?? MatchCatalog.DefaultPort;
    internal string MapScene => Room.Scene ?? defaultMap;
    internal string Map => MatchCatalog.MapName(MapScene);
    internal bool HasKey(Guid room) => returnKeys.ContainsKey(room);
    internal bool WasDeployed(Guid room) => returnKeys.TryGetValue(room, out var ticket) && ticket.Deployed;

    // 只有浏览和广播房间时才需要局域网发现。
    internal MatchDiscovery Discovery
    {
        get
        {
            if (discovery) return discovery;
            discovery = gameObject.AddComponent<MatchDiscovery>();
            discovery.Initialize(Notify);
            return discovery;
        }
    }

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
        if (active || !lobby || !lobby.HasModels || !lobbyCanvas || !lobbyCamera)
        {
            Debug.LogError("大厅需要唯一的对局入口、角色预制体、大厅画布和相机。", this);
            enabled = false;
            return;
        }
        active = this;
        var preview = Battlefield.Find(SceneManager.GetActiveScene());
        if (preview) defaultMap = preview.gameObject.scene.name;
        Profile = new LocalProfile(lobby, transform);
        panel = new MatchPanel(this, lobbyCanvas);
        lobbyCamera.SetActive(!preview);
        panel.Home();
        if (preview) Solo();
    }

    // 单机准备装备后直接进入战场，不创建联机会话。
    internal void Solo()
    {
        if (IsOnline || battleScene != null) return;
        if (!MatchCatalog.Available(MapScene)) { Notify("未找到默认战场，请检查构建场景"); return; }
        BeginRound();
    }

    // 单机与房主共用开局入口。装备确认后再锁定首批席位，房间只投影当前进度。
    private void BeginRound()
    {
        if (Phase != RoomPhase.Waiting || battleScene != null) return;
        if (!Profile.PrepareLocalKit(out localKit, out var error)) { Notify(error); return; }
        SetPhase(RoomPhase.Loading);
        LoadMap();
    }

    // 主机只保存一份房间阶段，单机在本地推进相同步骤。
    private void SetPhase(RoomPhase next)
    {
        if (Server != null) Server.PublishPhase(next);
        else offlinePhase = next;
    }

    // 只有权威端推进首批。单机两个等待条件自然满足，同一帧即可放行。
    private void AdvanceRound()
    {
        if (!battle || online?.IsServer == false || Phase is RoomPhase.Waiting or RoomPhase.Playing) return;
        try
        {
            if (Phase == RoomPhase.Loading)
            {
                if (Server?.WaitingForMaps == true) return;
                PrepareActors();
                SetPhase(RoomPhase.Synchronizing);
                online?.SendInitialStates();
            }
            if (Server?.WaitingForData == true) return;
            battle.ActivateInitial();
            online?.ReleaseInitial();
            SetPhase(RoomPhase.Playing);
            panel.EnterGame();
        }
        catch (Exception error)
        {
            // 初始化中途出错不能在下一帧重复生成一套角色。
            Debug.LogException(error, this);
            Exit("战场初始化失败，请检查角色与装备配置");
        }
    }

    // 先为主机与首批玩家分配出生位置，再准备地图中的敌人。
    private void PrepareActors()
    {
        var mode = online?.Room.Mode ?? MatchMode.Offline;
        uint id = 1;
        uint Next() => online?.NextId() ?? ++id;
        Action<Player> bind = online == null ? null : online.BindHost;
        battle.SpawnHuman(online?.Room.Self ?? id, mode, true, Profile.Model, localKit, bind);
        localKit = null;
        online?.PrepareFirstPlayers();
        battle.SpawnEnemies(mode, Next, bind);
    }

    // 联机会话提供房间和入场通知，大厅负责切图与页面过渡。
    private void BeginOnline(bool server, ushort port)
    {
        online = new OnlineSession(gameObject, Profile, returnKeys, server, port, motionRate);
        online.StartRequested += BeginRound;
        online.RoomChanged += OnRoomChanged;
        online.Entered += panel.EnterGame;
        online.Notice += Notify;
    }

    internal void Host(MatchMode mode, ushort port, int limit, bool late, string scene, int viewDistance)
    {
        if (IsOnline || battleScene != null) return;
        if (!MatchCatalog.Available(scene)) { Notify("所选地图不可用"); return; }
        try
        {
            BeginOnline(true, port);
            online.Host(MaxPlayers, mode, limit, late, scene, Discovery, viewDistance);
            panel.Waiting();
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
        panel.Connecting();
        try
        {
            BeginOnline(false, port);
            online.Join(address);
        }
        catch (Exception error)
        {
            Debug.LogWarning(error.Message);
            StopSession();
            panel.Browse();
            Notify("无法连接，请检查地址和端口");
        }
    }

    // 中途加入者可以继续整备，已确认的首批或重连席位自动开始载图。
    private void OnRoomChanged(bool entered)
    {
        var room = Room;
        if (!online.IsServer && room.Running && room.Prepared && battleScene == null) LoadMap();
        else if (entered) panel.Waiting();
        else panel.RoomChanged();
    }

    internal void Ready(bool value) => online?.Ready(value);
    internal void SetMenuOpen(bool open)
    {
        if (battle) battle.SetMenuOpen(open);
    }

    internal void Notify(string text) => panel.Notify(text);

    // 地图独立加载。切换时大厅仍能处理网络消息和取消请求。
    private void LoadMap()
    {
        battleScene = MapScene;
        panel.Loading("正在载入 " + Map, Leave);
        Scene scene = SceneManager.GetSceneByName(battleScene);
        if (scene.isLoaded) { MapReady(scene); return; }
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
            if (!returning) MapReady(loaded);
        };
    }

    // 先切换活动场景，让本局创建的节点随战场卸载。初始化成功后才报告就绪。
    private void MapReady(Scene scene)
    {
        battle = Battlefield.Find(scene);
        Player enemy = null;
        bool needsAI = online == null || online.IsServer && online.Room.Mode != MatchMode.Versus;
        if (needsAI && (!enemyPrefab || !enemyPrefab.TryGetComponent(out enemy)))
        {
            Exit("大厅缺少有效的敌人预制体");
            return;
        }
        // 编辑器直接从战场启动时它已经是活动场景，重复设为活动场景会返回 false。
        if (!battle || (SceneManager.GetActiveScene() != scene && !SceneManager.SetActiveScene(scene)) ||
            !battle.Initialize(lobby, enemy, Profile.Sensitivity, online?.IsServer ?? true))
        {
            Exit("地图缺少可用的战场入口");
            return;
        }
        // 房间可扩大观察范围，交互精度始终按本局所有武器的最大射程和提前量确定。
        int combatDistance = ActorInterest.MinimumDistance(Profile.Role.ManifestCatalog);
        battle.SetDistances(combatDistance,
            online?.Room.ViewDistance ?? Mathf.Max(ActorInterest.DefaultDistance, combatDistance));
        if (online != null)
        {
            panel.Loading("正在等待玩家与装备就绪 " + Map, Leave);
            online.MapReady(battle);
        }
        AdvanceRound();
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
            // 角色、枪械与大厅预览可能共享资源。场景退完后再统一回收无引用的模型。
            yield return Resources.UnloadUnusedAssets();
            lobbyCamera.SetActive(true);
        }
        returning = false;
        if (online) panel.Browse();
        else panel.Home();
        if (!string.IsNullOrEmpty(reason)) Notify(reason);
    }

    // 页面操作可能同步关闭会话。取最新的连接和战场再推进。
    private void Update()
    {
        if (online?.DisconnectReason is string reason)
        {
            Exit(reason);
            return;
        }
        panel.Tick();
        online?.Tick();
        AdvanceRound();
    }

    private void LateUpdate()
    {
        Profile.Flush();
        online?.Sample();
    }

    // 先停止入站操作与网络订阅，再销毁游戏实体。席位凭据随大厅保留。
    private void StopSession()
    {
        if (discovery) discovery.Close();
        online?.Dispose();
        online = null;
        offlinePhase = RoomPhase.Waiting;
        localKit = null;
        if (battle) battle.Release();
        battle = null;
    }

    private void OnDisable()
    {
        if (active != this) return;
        panel?.Dispose();
        StopSession();
        Profile?.Dispose();
        active = null;
    }
}
