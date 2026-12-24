using UnityEngine;
using UnityEngine.SceneManagement;

// 从实际画面中心选择最近的有效表面，同一角色重复使用自己的命中缓存。
internal sealed class ReticleTarget
{
    private readonly CharacterRaycast raycast = new CharacterRaycast();

    // 这里只提供真实接触点。等动画流拿到本帧胸口和枪托位置，再决定是否汇聚。
    internal Vector3 Resolve(in Ray ray, float distance, Transform character)
    {
        return raycast.TryFindHit(character.gameObject.scene.GetPhysicsScene(), ray, distance, character, out var hit)
            ? hit.point : ray.GetPoint(distance);
    }
}
