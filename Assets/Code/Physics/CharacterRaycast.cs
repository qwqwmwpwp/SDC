using System;
using UnityEngine;

// 为准星和子弹查询最近的实体或身体受击区，排除移动胶囊、尸体物理外形及普通触发器。
internal sealed class CharacterRaycast
{
    private static int mask, hurtLayer;
    private RaycastHit[] hits = new RaycastHit[8];

    // 在主线程装载场景之前读取项目物理层，避免序列化构造期间访问引擎。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ReadLayers()
    {
        mask = Physics.DefaultRaycastLayers & ~LayerMask.GetMask("CharacterMotor", "CharacterRagdoll");
        hurtLayer = LayerMask.NameToLayer("CharacterHurtbox");
    }

    // 先尝试首个接触，遇到自身或无关触发器时在所有候选中选择最近有效表面。
    internal bool TryFindHit(PhysicsScene scene, Ray ray, float maxDistance, Transform character, out RaycastHit nearest)
    {
        if (!scene.Raycast(ray.origin, ray.direction, out nearest, maxDistance,
                mask, QueryTriggerInteraction.Collide))
            return false;
        if (Accept(nearest.collider, character))
            return true;

        // 缓存满时重查，避免自身与交互触发器遮掉后方表面。
        int count;
        while (true)
        {
            count = scene.Raycast(ray.origin, ray.direction, hits, maxDistance,
                mask, QueryTriggerInteraction.Collide);
            if (count < hits.Length) break;
            Array.Resize(ref hits, hits.Length * 2);
        }

        nearest = default;
        float closest = maxDistance;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.distance <= closest && Accept(hit.collider, character))
            {
                nearest = hit;
                closest = hit.distance;
            }
        }
        return nearest.collider != null;
    }

    // 只接受他人的受击触发器及场景实体。
    private static bool Accept(Collider collider, Transform shooter) =>
        (!collider.isTrigger || collider.gameObject.layer == hurtLayer) && !collider.transform.IsChildOf(shooter);
}
