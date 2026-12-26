using System;
using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.SceneManagement;

// 单机和联机使用相同的阵营与出场规则。
internal enum MatchMode : byte { Offline, Coop, Versus, Mixed }
internal enum RoomPhase : byte { Waiting, Loading, Synchronizing, Playing }

// 地图只保存出生位置和巡逻路线。角色资源由对局提供，实例与地面库存随战场释放。
[DisallowMultipleComponent, DefaultExecutionOrder(20)]
public sealed class Battlefield : MonoBehaviour
{
    [Serializable]
    private struct EnemySpawn
    {
        public Transform origin;
        public Transform[] patrolPoints;
    }

    [SerializeField] private Transform playerSpawn;
    [SerializeField] private EnemySpawn[] enemySpawns = Array.Empty<EnemySpawn>();
    [SerializeField] private ShoulderCameraRig cameraRig;
    [SerializeField] internal BattleUI battleUI;

    private readonly List<Player> actors = new();
    private LobbyAssets catalog;
    private ActorVisibility visibility;
    private float combatDistance;
    internal float ViewDistance { get; private set; } = ActorInterest.DefaultDistance;
    private Player enemyPrefab;
    private Transform staging;
    private bool authority;
    private InventoryGround ground;
    internal Player Local { get; private set; }

    // 在分配本局角色前一次设置。改变视距不扩大 AI 的感知或攻击范围。
    internal void SetDistances(float combat, float view)
    {
        combatDistance = combat;
        ViewDistance = view;
    }

    // 仅查找指定场景的独立根节点，避免取到正在退出的上一张地图。
    internal static Battlefield Find(Scene scene)
    {
        if (!scene.isLoaded) return null;
        foreach (var root in scene.GetRootGameObjects())
            if (root.TryGetComponent(out Battlefield map)) return map;
        return null;
    }

    internal bool Initialize(LobbyAssets models, Player enemy, float sensitivity, bool authority)
    {
        if (!isActiveAndEnabled || !cameraRig || !battleUI || !battleUI.IsConfigured) return false;
        // 客机只按主机下发的位姿生成副本，不依赖本地布点与排列顺序。
        if (authority && (!playerSpawn || Array.Exists(enemySpawns, s => !s.origin))) return false;
        catalog = models;
        enemyPrefab = enemy;
        this.authority = authority;
        if (authority) ground = new InventoryGround();
        cameraRig.SensitivityScale = sensitivity;
        // 预制体自身可以是激活的。实例化时就要阻止 Awake，等绑定身份与同步端后再放行。
        staging = new GameObject("待入场角色").transform;
        staging.gameObject.SetActive(false);
        staging.SetParent(transform, true);
        visibility = new ActorVisibility(models, staging);
        return true;
    }

    // 从出生点附近向外寻找有地面、站得下且没有其他角色占用的位置。
    private Vector3 FindSpawn(Transform origin)
    {
        Physics.SyncTransforms();
        for (int ring = 1; ring <= 5; ++ring)
        for (int step = 0; step < ring * 8; ++step)
        {
            var point = origin.position + Quaternion.Euler(0f, 45f * step / ring, 0f) * origin.right * (1.6f * ring);
            if (!Physics.Raycast(point + Vector3.up, Vector3.down, out var floor, 2f, CharacterPhysics.GameplayMask,
                QueryTriggerInteraction.Ignore) || floor.normal.y < 0.7f) continue;
            point = floor.point + Vector3.up * 0.01f;
            if (Reserved(point)) continue;
            if (!Physics.CheckCapsule(point + Vector3.up * 0.38f, point + Vector3.up * 1.5f, 0.35f,
                CharacterPhysics.GameplayMask, QueryTriggerInteraction.Ignore)) return point;
        }
        return origin.position;
    }

    // 首批角色都未激活，物理查询看不到他们的胶囊体，需同时避开已分配的位置。
    private bool Reserved(Vector3 point)
    {
        if (Local && Local.isActiveAndEnabled) return false;
        foreach (var actor in actors)
            if (!actor.isActiveAndEnabled && (actor.transform.position - point).sqrMagnitude < .7f * .7f)
                return true;
        return false;
    }

    // 房主与单机玩家使用地图起点，其他操作者避开已占用的出生点。
    internal void SpawnHuman(uint id, MatchMode mode, bool local, byte model, LoadoutKit kit, Action<Player> bind = null)
    {
        int faction = mode is MatchMode.Versus or MatchMode.Mixed ? (int)id + 2 : 1;
        // 迟入者等待确认时不预占场上位置，正式放行时再查一次可用空间。
        Vector3 position = local || (Local && Local.isActiveAndEnabled) ? playerSpawn.position : FindSpawn(playerSpawn);
        Spawn(id, -1, local, faction, model, position, playerSpawn.rotation, kit, bind);
    }

    // 仅主机和单机分配巡逻路线。Bot 保留原出生序号，实体身份由 ActorId 区分。
    internal void SpawnEnemies(MatchMode mode, Func<uint> nextId, Action<Player> bind = null)
    {
        if (mode == MatchMode.Versus) return;
        for (int i = 0; i < enemySpawns.Length; ++i)
        {
            var spawn = enemySpawns[i];
            Spawn(nextId(), i, false, 2, 0, spawn.origin.position, spawn.origin.rotation, null, bind, spawn.patrolPoints);
        }
    }

    // 副本只采用已确定的身份、阵营和出生位置，不再分配本地装备。
    internal void SpawnReplica(uint id, int bot, bool local, int faction, byte model, Vector3 position,
        float yaw, Action<Player> bind) =>
        Spawn(id, bot, local, faction, model, position, Quaternion.Euler(0f, yaw, 0f), null, bind);

    // 在停用的场景节点下实例化，先绑定身份、库存与可选的同步端，再允许 Awake 和 OnEnable。
    private void Spawn(uint id, int bot, bool local, int faction, byte model, Vector3 position,
        Quaternion rotation, LoadoutKit kit, Action<Player> bind, Transform[] patrolPoints = null)
    {
        // 所有人从无模型的逻辑模板生成。只在权威端给机器人配置 AI 输入。
        Player source = bot >= 0 && authority ? enemyPrefab : catalog.Runtime;
        var actor = Instantiate(source, position, rotation, staging);
        actor.gameObject.SetActive(false);
        actor.transform.SetParent(null, true);
        actor.name = source.name + " #" + id;
        actor.Configure(id, bot, local, faction, authority, model);
        actors.Add(actor);
        actor.BattleActors = actors;
        if (local)
        {
            Local = actor;
            visibility.BindLocal(actor);
        }
        actor.Input.Bind(new CharacterInputSetup(local, authority && actor.IsBot, cameraRig, actors, patrolPoints));
        if (actor.TryGetComponent(out LocalRoleBackpack backpack)) backpack.enabled = local;
        if (authority) actor.Inventory = new BattleInventory(actor, kit, ground);
        if (authority && actor.IsBot) actor.PreparePatrol(combatDistance, ViewDistance);
        bind?.Invoke(actor);
        // 个人出生包最后抵达。确认本机库存之前就开始准备视距内的替代外形。
        if (local) RefreshViews();
        else if (Local) visibility.Refresh(actor, Local.InteractionPosition, ViewDistance);
    }

    // 角色根节点一直停用到放行。等待期间没有刚体、受击区、输入、AI 或开窗订阅。
    internal void Activate(Player actor)
    {
        if (actor.gameObject.activeSelf) return;
        actor.gameObject.SetActive(true);
        if (actor.IsLocal)
        {
            BindView(actor);
            RefreshViews();
        }
        else if (Local) visibility.Refresh(actor, Local.InteractionPosition, ViewDistance);
    }

    // 首批在同一帧启用，后加入者只会在本局放行之后单独创建。
    internal void ActivateInitial()
    {
        foreach (var actor in actors) Activate(actor);
    }

    // 中途加入确认可能晚于场上其他角色的移动，在真正出现前重新选择空位。
    internal void ActivateLate(Player actor)
    {
        actor.transform.position = FindSpawn(playerSpawn);
        Activate(actor);
    }

    // 进入菜单即撤销尚未提交的操作，关闭后由输入管线重新采样。
    internal void SetMenuOpen(bool open)
    {
        if (Local) Local.Input.SetMenuOpen(open);
    }

    // 显示范围仅取本机观察者，主机的其他连接只能改变各自的网络订阅。
    private void RefreshViews()
    {
        var center = Local.InteractionPosition;
        foreach (var actor in actors)
            if (actor && actor != Local) visibility.Refresh(actor, center, ViewDistance);
    }

    private void Update()
    {
        if (Local) RefreshViews();
        if (!authority) return;
        foreach (var actor in actors)
            if (actor && actor.Inventory is { IsOpen: true } inventory) inventory.CheckAccess();
    }

    // 单个离线席位被回收时只释放对应实体。
    internal void Remove(Player actor)
    {
        if (actor && !actor.IsLocal && actors.Remove(actor)) Despawn(actor);
    }

    private void Despawn(Player actor)
    {
        visibility.Forget(actor);
        actor.Inventory?.Dispose();
        actor.Inventory = null;
        actor.gameObject.SetActive(false);
        Destroy(actor.gameObject);
    }

    // 切回大厅时在卸载场景前结束所有窗口、解绑镜头并释放本局掉落。
    internal void Release()
    {
        if (Local) BindView(null);
        Local = null;
        foreach (var actor in actors)
            if (actor) Despawn(actor);
        actors.Clear();
        ground?.Clear();
        ground = null;
        authority = false;
    }

    // 角色退场时先解除观察者，再卸载地图。
    private void BindView(Player player)
    {
        if (cameraRig) cameraRig.Bind(player);
        if (battleUI) battleUI.Bind(player);
    }

#if UNITY_EDITOR
    // 选中出生点或巡逻点进行编辑时，仍能看到出生朝向和整条路线。
    private void OnDrawGizmos()
    {
        if (Application.isPlaying) return;
        Gizmos.color = Color.cyan;
        if (playerSpawn) DrawSpawn(playerSpawn);
        foreach (var spawn in enemySpawns)
        {
            if (!spawn.origin) continue;
            Gizmos.color = new Color(1f, .45f, .15f);
            DrawSpawn(spawn.origin);
            if (spawn.patrolPoints == null) continue;
            Transform previous = spawn.origin, first = null;
            foreach (var point in spawn.patrolPoints)
            {
                if (!point) continue;
                Gizmos.DrawLine(previous.position, point.position);
                Gizmos.color = Color.yellow;
                Gizmos.DrawWireSphere(point.position, .15f);
                if (!first) first = point;
                previous = point;
            }
            if (first && previous != first) Gizmos.DrawLine(previous.position, first.position);
        }
    }

    private static void DrawSpawn(Transform origin)
    {
        Gizmos.DrawWireSphere(origin.position, .35f);
        Gizmos.DrawRay(origin.position, origin.forward);
    }
#endif
}
