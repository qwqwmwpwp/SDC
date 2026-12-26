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

    // 权威射线只查场景。人物由该发所见时刻的逻辑体提供，不受房主外观加载影响。
    internal static bool TryWorld(PhysicsScene scene, Ray ray, float distance, out RaycastHit hit) =>
        scene.Raycast(ray.origin, ray.direction, out hit, distance, mask & ~(1 << hurtLayer),
            QueryTriggerInteraction.Ignore);

    // 开火和准星提示按同一段胸口到枪口的线查阻挡。同步时机由调用方决定。
    internal bool TryFindMuzzleBlock(PhysicsScene scene, Vector3 shoulder, Vector3 muzzle, Transform shooter,
        out RaycastHit hit)
    {
        hit = default;
        Vector3 barrel = muzzle - shoulder;
        return barrel.sqrMagnitude > 0f && TryFindHit(scene, new Ray(shoulder, barrel), barrel.magnitude, shooter, out hit);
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

    // 死亡起势和布娃娃都可能保留受击触发器，致死后立即穿过，活着的友方仍挡弹。
    private static bool Accept(Collider collider, Transform shooter)
    {
        if (collider.transform.IsChildOf(shooter)) return false;
        if (collider.gameObject.layer != hurtLayer) return !collider.isTrigger;
        return collider.TryGetComponent(out CharacterHurtbox box) && box.isActiveAndEnabled &&
            box.Owner && !box.Owner.IsDead;
    }
}
