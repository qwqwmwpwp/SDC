using System;
using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.SceneManagement;

// 单机和联机使用相同的阵营与出场规则。
internal enum MatchMode : byte { Offline, Coop, Versus, Mixed }
internal enum RoomPhase : byte { Waiting, Loading, Synchronizing, Playing }

// 每张地图独立维护角色、地面库存和观察者。运行时玩家始终从所选角色预制体生成。
[DisallowMultipleComponent, DefaultExecutionOrder(20)]
public sealed class Battlefield : MonoBehaviour
{
    [SerializeField] private Player playerTemplate;
    [SerializeField] private EnemyInputPipeline[] enemyTemplates;
    [SerializeField] private ShoulderCameraRig cameraRig;
    [SerializeField] private LocalHealthHud healthHud;
    [SerializeField] private LocalWeaponHud weaponHud;
    [SerializeField] private byte sceneModel;

    private readonly List<Player> actors = new();
    private Func<byte, Player> resolveModel;
    private PlayerInputPipeline localInput;
    private bool authority;
    private InventoryGround ground;
    internal Player Local { get; private set; }
    internal byte DefaultModel => sceneModel;

    // 仅查找指定场景的独立根节点，避免取到正在退出的上一张地图。
    internal static Battlefield Find(Scene scene)
    {
        if (!scene.isLoaded) return null;
        foreach (var root in scene.GetRootGameObjects())
            if (root.TryGetComponent(out Battlefield map)) return map;
        return null;
    }

    // 角色在同一地图的玩家和敌人模板均停用时才允许生成。
    internal bool Initialize(Func<byte, Player> model, float sensitivity, bool authority)
    {
        if (!isActiveAndEnabled || !playerTemplate || !cameraRig || !healthHud || !weaponHud ||
            playerTemplate.gameObject.activeSelf || enemyTemplates == null ||
            Array.Exists(enemyTemplates, t => !t || t.gameObject.activeSelf)) return false;
        resolveModel = model;
        this.authority = authority;
        if (authority) ground = new InventoryGround();
        cameraRig.SensitivityScale = sensitivity;
        return true;
    }

    // 房主使用原出生点，其他玩家在其附近寻找可用位置。
    private Vector3 StartPosition(bool local)
    {
        var origin = playerTemplate.transform;
        return local ? origin.position : FindSpawn(origin);
    }

    // 从出生点附近向外寻找有地面、站得下且没有其他角色占用的位置。
    private Vector3 FindSpawn(Transform origin)
    {
        Physics.SyncTransforms();
        for (int ring = 1; ring <= 5; ++ring)
        for (int step = 0; step < ring * 8; ++step)
        {
            var point = origin.position + Quaternion.Euler(0f, 45f * step / ring, 0f) * origin.right * (1.6f * ring);
            if (!Physics.Raycast(point + Vector3.up, Vector3.down, out var floor, 2f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore) || floor.normal.y < 0.7f) continue;
            point = floor.point + Vector3.up * 0.01f;
            if (Reserved(point)) continue;
            if (!Physics.CheckCapsule(point + Vector3.up * 0.38f, point + Vector3.up * 1.5f, 0.35f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return point;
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
        Vector3 position = Local && Local.isActiveAndEnabled ? playerTemplate.transform.position : StartPosition(local);
        Spawn(id, -1, local, faction, model, position, playerTemplate.transform.rotation, kit, bind);
    }

    // 敌人沿用场景巡逻点。统一在首批玩家就位后创建。
    internal void SpawnEnemies(MatchMode mode, Func<uint> nextId, Action<Player> bind = null)
    {
        if (mode == MatchMode.Versus) return;
        for (int i = 0; i < enemyTemplates.Length; ++i)
        {
            var origin = enemyTemplates[i].transform;
            Spawn(nextId(), i, false, 2, 0, origin.position, origin.rotation, null, bind);
        }
    }

    // 副本只采用已确定的身份、阵营和出生位置，不再分配本地装备。
    internal void SpawnReplica(uint id, int bot, bool local, int faction, byte model, Vector3 position,
        float yaw, Action<Player> bind) =>
        Spawn(id, bot, local, faction, model, position, Quaternion.Euler(0f, yaw, 0f), null, bind);

    // 在停用的场景节点下实例化，先绑定身份、库存与可选的同步端，再允许 Awake 和 OnEnable。
    private void Spawn(uint id, int bot, bool local, int faction, byte model, Vector3 position,
        Quaternion rotation, LoadoutKit kit, Action<Player> bind)
    {
        Player source = bot >= 0 ? enemyTemplates[bot].GetComponent<Player>() : resolveModel(model);
        var actor = Instantiate(source, position, rotation, playerTemplate.transform);
        actor.gameObject.SetActive(false);
        actor.transform.SetParent(null, true);
        actor.name = source.name + " #" + id;
        actor.Configure(id, bot, local, faction, authority, model);
        actors.Add(actor);
        if (local) Local = actor;
        if (actor.TryGetComponent(out PlayerInputPipeline input))
        {
            input.enabled = local;
            if (local)
            {
                localInput = input;
                input.MenuBlocked = true;
                input.Bind(cameraRig);
            }
        }
        if (actor.TryGetComponent(out EnemyInputPipeline ai))
        {
            ai.enabled = authority && actor.IsBot;
            if (ai.enabled) ai.Bind(actors);
        }
        if (actor.TryGetComponent(out LocalRoleBackpack backpack)) backpack.enabled = local;
        if (!local)
        {
            var ui = actor.GetComponentInChildren<LoadoutTemplateUI>(true);
            if (ui) ui.gameObject.SetActive(false);
        }
        if (authority) actor.Inventory = new BattleInventory(actor, kit, ground);
        bind?.Invoke(actor);
    }

    // 角色根节点一直停用到放行。等待期间没有刚体、受击区、输入、AI 或开窗订阅。
    internal void Activate(Player actor)
    {
        if (actor.gameObject.activeSelf) return;
        actor.gameObject.SetActive(true);
        if (actor.IsLocal) BindView(actor);
    }

    // 首批在同一帧启用，后加入者只会在本局放行之后单独创建。
    internal void ActivateInitial()
    {
        foreach (var actor in actors) Activate(actor);
    }

    // 中途加入确认可能晚于场上其他角色的移动，在真正出现前重新选择空位。
    internal void ActivateLate(Player actor)
    {
        actor.transform.position = StartPosition(false);
        Activate(actor);
    }

    // 进入菜单即撤销尚未提交的操作，关闭后由输入管线重新采样。
    internal void SetMenuOpen(bool open)
    {
        if (!localInput || localInput.MenuBlocked == open) return;
        localInput.MenuBlocked = open;
        if (open) Local.CancelWeaponInput();
    }

    // 由权威端在角色本帧更新后复核仍开启的拾取窗口。
    private void Update()
    {
        if (!authority) return;
        foreach (var actor in actors)
            if (actor && actor.Inventory is { IsOpen: true } inventory) inventory.CheckAccess();
    }

    // 单个离线席位被回收时只释放对应实体。
    internal void Remove(Player actor)
    {
        if (actor && !actor.IsLocal && actors.Remove(actor)) Despawn(actor);
    }

    private static void Despawn(Player actor)
    {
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
        localInput = null;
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
        if (healthHud) healthHud.Bind(player);
        if (weaponHud) weaponHud.Bind(player);
    }
}
