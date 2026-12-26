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

    // 仅查找指定场景的独立根节点，避免取到正在退出的上一张地图。
    internal static Battlefield Find(Scene scene)
    {
        if (!scene.isLoaded) return null;
        foreach (var root in scene.GetRootGameObjects())
            if (root.TryGetComponent(out Battlefield map)) return map;
        return null;
    }

    private readonly List<Player> actors = new();
    private readonly Dictionary<uint, Player> active = new();
    private Player human, enemy;
    private Transform staging;
    private BattleClient client;
    internal BattleWorld World { get; private set; }
    internal Player Local => client?.Local;
    internal Transform[] Route(int index) => enemySpawns[index].patrolPoints;
    internal float MaxHealth(bool bot) => (bot ? enemy : human).GetComponent<CharacterHealth>().MaxHealth;
    internal Player FindActive(uint id) => active.TryGetValue(id, out var actor) ? actor : null;

    // 地图只提供场景对象与出生配置。战场运行和本机观察分别接入，不从 Local 推断权威。
    internal bool Initialize(LobbyAssets models, Player enemyPrefab, bool authority,
        float combat, IBattleReplication replication)
    {
        if (!isActiveAndEnabled || authority && (!playerSpawn || Array.Exists(enemySpawns, s => !s.origin)))
            return false;
        human = models.Runtime;
        enemy = enemyPrefab;
        staging = new GameObject("待入场角色").transform;
        staging.gameObject.SetActive(false);
        staging.SetParent(transform, true);
        if (authority) World = new BattleWorld(this, enemy, combat, replication);
        return true;
    }

    internal bool OpenView(LobbyAssets catalog, float sensitivity, float radius)
    {
        if (!cameraRig || !battleUI || !battleUI.IsConfigured) return false;
        cameraRig.SensitivityScale = sensitivity;
        client = new BattleClient(cameraRig, battleUI, catalog, staging, actors, radius);
        return true;
    }

    // 从出生点附近向外寻找有地面、站得下且没有其他角色占用的位置。
    private Vector3 FindSpawn(bool initial)
    {
        Physics.SyncTransforms();
        for (int ring = 1; ring <= 5; ++ring)
        for (int step = 0; step < ring * 8; ++step)
        {
            var offset = Quaternion.Euler(0f, 45f * step / ring, 0f) * playerSpawn.right;
            var point = playerSpawn.position + offset * (1.6f * ring);
            if (!Physics.Raycast(point + Vector3.up, Vector3.down, out var floor, 2f, CharacterPhysics.GameplayMask,
                QueryTriggerInteraction.Ignore) || floor.normal.y < 0.7f) continue;
            point = floor.point + Vector3.up * 0.01f;
            if (initial && Reserved(point)) continue;
            if (!Physics.CheckCapsule(point + Vector3.up * 0.38f, point + Vector3.up * 1.5f, 0.35f,
                CharacterPhysics.GameplayMask, QueryTriggerInteraction.Ignore)) return point;
        }
        return playerSpawn.position;
    }

    // 首批角色都未激活，物理查询看不到他们的胶囊体，需同时避开已分配的位置。
    private bool Reserved(Vector3 point)
    {
        foreach (var actor in actors)
            if (!actor.isActiveAndEnabled && (actor.transform.position - point).sqrMagnitude < .7f * .7f)
                return true;
        return false;
    }

    // 首批远端一起预留位置，补入者等装备确认后再按场上实际占用选点。
    internal void SpawnHuman(uint id, MatchMode mode, bool local, byte model, LoadoutKit kit, bool initial = true)
    {
        var position = initial && !local ? FindSpawn(initial: true) : playerSpawn.position;
        World.AddHuman(id, mode, local, model, kit, position, playerSpawn.eulerAngles.y);
    }

    internal void SpawnEnemies(MatchMode mode, Func<uint> nextId)
    {
        if (mode == MatchMode.Versus) return;
        for (int i = 0; i < enemySpawns.Length; ++i)
        {
            var origin = enemySpawns[i].origin;
            World.AddBot(nextId(), i, origin.position, origin.eulerAngles.y);
        }
    }

    internal Player SpawnReplica(uint id, int bot, bool local, int faction, byte model, Vector3 position, float yaw)
    {
        var state = new BattleActor(id, bot, faction, model, position, yaw, MaxHealth(false), false);
        var actor = Create(state, local);
        Prepare(actor);
        return actor;
    }

    // 所有绑定在激活前完成。场景只索引活跃实例，休眠记录不占用物理对象。
    internal Player Create(BattleActor state, bool local)
    {
        bool ai = state.Authoritative && state.BotIndex >= 0;
        var source = ai ? enemy : human;
        var actor = Instantiate(source, state.Position, Quaternion.Euler(0f, state.Yaw, 0f), staging);
        actor.gameObject.SetActive(false);
        actor.transform.SetParent(null, true);
        actor.name = source.name + " #" + state.Id;
        actor.Configure(state, local, ai);
        actors.Add(actor);
        active.Add(state.Id, actor);
        actor.BattleActors = actors;
        actor.Input.Bind(new CharacterInputSetup(local, ai, local ? cameraRig : null, actors,
            ai ? Route(state.BotIndex) : null));
        return actor;
    }

    internal void Prepare(Player actor)
    {
        if (actor.TryGetComponent(out LocalRoleBackpack backpack)) backpack.enabled = actor.IsLocal;
        client?.Prepare(actor, backpack);
    }

    internal void Activate(Player actor)
    {
        if (actor.gameObject.activeSelf) return;
        actor.gameObject.SetActive(true);
        if (actor.IsBot && actor.IsAuthority) actor.ResumePatrol();
        client?.Activate(actor);
    }

    internal void ActivateInitial()
    {
        World?.Start();
        foreach (var actor in actors) Activate(actor);
    }

    internal void ActivateLate(Player actor)
    {
        actor.Record.Position = actor.transform.position = FindSpawn(initial: false);
        Activate(actor);
    }

    private void Update()
    {
        client?.Refresh();
        if (World == null) return;
        foreach (var actor in actors)
            if (actor) actor.Inventory?.CheckAccess();
    }

    internal void Publish()
    {
        if (World == null) return;
        foreach (var actor in actors) actor.PublishState();
        World.Advance();
    }

    internal void Remove(Player actor)
    {
        if (actor && active.Remove(actor.ActorId))
        {
            actors.Remove(actor);
            Despawn(actor);
        }
    }

    private void Despawn(Player actor)
    {
        client?.Forget(actor);
        actor.Inventory?.Dispose();
        actor.Inventory = null;
        actor.LocalShots = null;
        actor.gameObject.SetActive(false);
        Destroy(actor.gameObject);
    }

    internal void Release()
    {
        client?.Close();
        foreach (var actor in actors)
            if (actor) Despawn(actor);
        actors.Clear();
        active.Clear();
        client = null;
        World?.Clear();
        World = null;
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
