using System;
using UnityEngine;

// 在指定物理场景中查找角色自身以外的最近命中，每个查询实例复用自己的缓存。
internal sealed class CharacterRaycast
{
    private RaycastHit[] hits = new RaycastHit[8];

    // 忽略角色根节点及其子碰撞体，返回射线范围内最近的实体表面。
    internal bool TryFindHit(PhysicsScene scene, Ray ray, float maxDistance, Transform character, out RaycastHit nearest)
    {
        if (!scene.Raycast(ray.origin, ray.direction, out nearest, maxDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        if (!nearest.collider.transform.IsChildOf(character))
            return true;

        // 最近表面属于自身时再收集所有候选，缓存满时重查，避免遗漏后方表面。
        int count;
        while (true)
        {
            count = scene.Raycast(ray.origin, ray.direction, hits, maxDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count < hits.Length) break;
            Array.Resize(ref hits, hits.Length * 2);
        }

        nearest = default;
        float closest = maxDistance;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.distance <= closest && !hit.collider.transform.IsChildOf(character))
            {
                nearest = hit;
                closest = hit.distance;
            }
        }
        return nearest.collider != null;
    }
}
