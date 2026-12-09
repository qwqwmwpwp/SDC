using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// 用场景指定的静态碰撞几何生成局部导航面，供遭遇中的角色查询路径。
[DefaultExecutionOrder(-100), DisallowMultipleComponent]
public sealed class EncounterNavigation : MonoBehaviour
{
    [SerializeField] private Transform[] geometry = System.Array.Empty<Transform>();
    [SerializeField] private Vector3 size = new Vector3(28f, 8f, 22f);
    private NavMeshData data;
    private NavMeshDataInstance instance;

    // 启用时从地面和障碍的碰撞体构建导航面，排除动态角色。
    private void OnEnable()
    {
        var sources = new List<NavMeshBuildSource>();
        var part = new List<NavMeshBuildSource>();
        var markups = new List<NavMeshBuildMarkup>();
        foreach (Transform root in geometry)
        {
            if (!root) continue;
            part.Clear();
            NavMeshBuilder.CollectSources(root, ~0, NavMeshCollectGeometry.PhysicsColliders, 0, markups, part);
            sources.AddRange(part);
        }
        data = NavMeshBuilder.BuildNavMeshData(NavMesh.GetSettingsByID(0), sources,
            new Bounds(Vector3.zero, size), transform.position, Quaternion.identity);
        if (data) instance = NavMesh.AddNavMeshData(data);
        if (!instance.valid) Debug.LogError("遭遇区域没有可用的导航面，请检查地面和障碍绑定。", this);
    }

    // 离开场景或停用时注销本组件拥有的导航数据。
    private void OnDisable()
    {
        if (instance.valid) instance.Remove();
        if (data) Destroy(data);
        data = null;
    }
}
