using System;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.SceneManagement;

// 只管理当前地图中的模板、出生点、镜头和 HUD，地图卸载时随场景一起销毁。
[DisallowMultipleComponent]
public sealed class Battlefield : MonoBehaviour
{
    [SerializeField] private Player playerTemplate;
    [SerializeField] private EnemyInputPipeline[] enemyTemplates;
    [SerializeField] private ShoulderCameraRig cameraRig;
    [SerializeField] private LocalHealthHud healthHud;
    [SerializeField] private LocalWeaponHud weaponHud;
    [SerializeField] private byte sceneModel;

    internal static readonly string[] Maps = { "SampleScene", "SampleScene_照小兔", "Factory_Buildings" };
    internal EnemyInputPipeline[] Enemies => enemyTemplates;
    internal byte DefaultModel => sceneModel;
    internal Quaternion StartRotation => playerTemplate.transform.rotation;

    // 联机只接受本地已登记并实际可加载的地图。
    internal static bool Available(string name) =>
        Array.IndexOf(Maps, name) >= 0 && Application.CanStreamedLevelBeLoaded(name);

    internal static string MapName(string name) => name switch
    {
        "SampleScene" => "训练场",
        "SampleScene_照小兔" => "训练场 · 照小兔",
        "Factory_Buildings" => "工厂",
        _ => name
    };

    // 仅查找指定场景的独立根节点，避免取到正在退出的上一张地图。
    internal static Battlefield Find(Scene scene)
    {
        if (!scene.isLoaded) return null;
        foreach (var root in scene.GetRootGameObjects())
            if (root.TryGetComponent(out Battlefield map)) return map;
        return null;
    }

    // 角色在同一地图的玩家和敌人模板均停用时才允许生成。
    internal bool Initialize(float sensitivity)
    {
        if (!isActiveAndEnabled || !playerTemplate || !cameraRig || !healthHud || !weaponHud ||
            playerTemplate.gameObject.activeSelf || enemyTemplates == null ||
            Array.Exists(enemyTemplates, t => !t || t.gameObject.activeSelf)) return false;
        cameraRig.SensitivityScale = sensitivity;
        return true;
    }

    // 房主使用原出生点，其他玩家在其附近寻找可用位置。
    internal Vector3 StartPosition(bool local)
    {
        var origin = playerTemplate.transform;
        return local ? origin.position : FindSpawn(origin);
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

    // 先在停用的场景模板下创建角色，确保角色位于战场，且身份和库存早于 Awake 就绪。
    internal Player Create(int bot, byte model, Player prefab, Vector3 position, Quaternion rotation)
    {
        Player source = bot >= 0 ? enemyTemplates[bot].GetComponent<Player>() :
            model == sceneModel ? playerTemplate : prefab;
        var actor = Instantiate(source, position, rotation, playerTemplate.transform);
        actor.gameObject.SetActive(false);
        actor.transform.SetParent(null, true);
        actor.name = source.name;
        return actor;
    }

    // 地图输入和显示只绑定本机操作者，AI 输入只由权威端执行。
    internal void Activate(Player actor, LoadoutKit kit)
    {
        bool local = actor.IsLocal;
        if (actor.TryGetComponent(out PlayerInputPipeline input))
        {
            input.enabled = local;
            if (local) input.Bind(cameraRig);
        }
        if (actor.TryGetComponent(out EnemyInputPipeline ai)) ai.enabled = MatchSession.IsServer && actor.IsBot;
        if (actor.TryGetComponent(out LocalRoleBackpack backpack)) backpack.enabled = local;
        if (!local)
        {
            var ui = actor.GetComponentInChildren<LoadoutTemplateUI>(true);
            if (ui) ui.gameObject.SetActive(false);
        }
        actor.Inventory = new InventorySession(actor, kit);
        actor.gameObject.SetActive(true);
        if (local) BindView(actor);
    }

    // 角色退场时先解除观察者，再卸载地图。
    internal void BindView(Player player)
    {
        if (cameraRig) cameraRig.Bind(player);
        if (healthHud) healthHud.Bind(player);
        if (weaponHud) weaponHud.Bind(player);
    }
}
