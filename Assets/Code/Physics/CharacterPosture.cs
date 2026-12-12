using System;
using UnityEngine;
using UnityEngine.SceneManagement;

// 管理移动胶囊的站立和卧地形态，独立于随骨骼移动的受击区。
internal sealed class CharacterPosture
{
    private readonly CapsuleCollider capsule;
    private readonly Vector3 center;
    private readonly float height;
    private readonly int direction;
    private Collider[] overlaps = new Collider[8];
    private bool low;
    internal bool IsLowered => low || !capsule;

    // 保存角色预制体的站姿尺寸和脚底高度。
    internal CharacterPosture(CapsuleCollider capsule)
    {
        this.capsule = capsule;
        if (!capsule) return;
        center = capsule.center;
        height = capsule.height;
        direction = capsule.direction;
    }

    // 将主胶囊平放在脚底高度，保持刚体和地面的碰撞。
    private void Lower()
    {
        if (low || !capsule) return;
        low = true;
        capsule.direction = 2;
        capsule.height = Mathf.Max(2f * capsule.radius, height * 0.85f);
        capsule.center = center + Vector3.down * (height * 0.5f - capsule.radius);
    }

    // 检查完整的站姿空间，忽略自身受击区、脚底接触误差及不碰撞的层。
    internal bool CanStand()
    {
        if (!low || !capsule) return true;
        Transform root = capsule.transform;
        Vector3 scale = root.lossyScale;
        float radius = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float halfLine = Mathf.Max(0f, height * Mathf.Abs(scale.y) * 0.5f - radius);
        Vector3 middle = root.TransformPoint(center);
        Vector3 axis = root.up * halfLine;
        int layer = root.gameObject.layer;
        int mask = 0;
        for (int i = 0; i < 32; i++)
            if (!Physics.GetIgnoreLayerCollision(layer, i)) mask |= 1 << i;
        PhysicsScene scene = root.gameObject.scene.GetPhysicsScene();
        int count;
        while (true)
        {
            count = scene.OverlapCapsule(middle - axis, middle + axis, Mathf.Max(0.001f, radius - 0.015f),
                overlaps, mask, QueryTriggerInteraction.Ignore);
            if (count < overlaps.Length) break;
            Array.Resize(ref overlaps, overlaps.Length * 2);
        }
        for (int i = 0; i < count; i++)
        {
            Collider other = overlaps[i];
            if (!other.transform.IsChildOf(root) && !Physics.GetIgnoreCollision(capsule, other))
                return false;
        }
        return true;
    }

    // 按本角色本轮行为输出更新主胶囊。
    internal void Apply(CapsuleDemand demand)
    {
        if (demand == CapsuleDemand.Lower) Lower();
        if (demand != CapsuleDemand.Stand || !low || !capsule) return;
        capsule.direction = direction;
        capsule.height = height;
        capsule.center = center;
        low = false;
    }
}
