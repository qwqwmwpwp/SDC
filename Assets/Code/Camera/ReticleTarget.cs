using UnityEngine;

// 从实际画面中心选择最近的有效表面，同一角色重复使用自己的命中缓存。
internal sealed class ReticleTarget
{
    private RaycastHit[] hits = new RaycastHit[8];

    // 过滤当前角色和所装备模型的所有子碰撞体，未命中时沿观察线取远点。
    internal Vector3 Resolve(Camera view, Transform character)
    {
        Ray ray = view.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        float distance = view.farClipPlane - view.nearClipPlane;
        if (!Physics.Raycast(ray, out var nearest, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return ray.GetPoint(distance);
        if (!nearest.collider.transform.IsChildOf(character))
            return nearest.point;

        // 肩后射线可能先打到自身，这时才查找后方最近的有效表面。
        int count;
        while (true)
        {
            count = Physics.RaycastNonAlloc(ray, hits, distance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            if (count < hits.Length)
                break;
            System.Array.Resize(ref hits, hits.Length * 2);
        }

        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.distance < distance && !hit.collider.transform.IsChildOf(character))
                distance = hit.distance;
        }
        return ray.GetPoint(distance);
    }
}
