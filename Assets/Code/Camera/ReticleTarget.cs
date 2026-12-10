using UnityEngine;
using UnityEngine.SceneManagement;

// 从实际画面中心选择最近的有效表面，同一角色重复使用自己的命中缓存。
internal sealed class ReticleTarget
{
    private readonly CharacterRaycast raycast = new CharacterRaycast();

    // 过滤当前角色和所装备模型的所有子碰撞体，未命中时沿观察线取远点。
    internal Vector3 Resolve(Camera view, Transform character)
    {
        Ray ray = view.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        float distance = view.farClipPlane - view.nearClipPlane;
        return raycast.TryFindHit(character.gameObject.scene.GetPhysicsScene(), ray, distance, character, out RaycastHit nearest)
            ? nearest.point : ray.GetPoint(distance);
    }
}
