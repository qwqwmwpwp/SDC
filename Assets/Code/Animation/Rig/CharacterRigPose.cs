using System;
using UnityEngine;
using UnityEngine.Animations.Rigging;

// 保存角色当前的姿态请求及其预制体绑定，由动画系统在模型求值前统一提交。
[Serializable]
public sealed class CharacterRigPose
{
    [SerializeField] private FootGroundingConstraint grounding;
    [SerializeField, Min(0f)] private float fullDetailDistance = 38f;
    [SerializeField, Min(0f)] private float simpleDetailDistance = 40f;
    internal bool Reduced { get; private set; }
    [SerializeField] private CharacterWeaponMount weaponMount;
    [SerializeField] private OverrideTransform torsoBend;
    public CharacterWeaponMount WeaponMount => weaponMount;
    private Quaternion torsoAxes = Quaternion.identity;
    private float influence = 1f;

    // 装配时记录角色轴到躯干 Pivot 的换算，避免每次命中用已经扭转的上帧骨架重新定轴。
    internal void BindCapsule(CapsuleCollider capsule)
    {
        grounding.data.capsule = capsule;
        var spine = torsoBend ? torsoBend.data.constrainedObject : null;
        if (spine) torsoAxes = Quaternion.Inverse(spine.rotation) * capsule.transform.rotation;
    }

    // 模型、手指和脚底采样共用本机视距的回差。全身动作只暂停约束，不改变精度。
    internal bool TryChangeDetail(float distanceSquared)
    {
        float near = Mathf.Max(0f, fullDetailDistance);
        float limit = Reduced ? near : Mathf.Max(near, simpleDetailDistance);
        bool next = distanceSquared > limit * limit;
        if (Reduced == next) return false;
        Reduced = next;
        return true;
    }

    // 站立姿态退出时立即释放约束，恢复时随全身动作一起淡入。
    internal void Apply(bool standing, float shoulder, float dt, float fade, Vector3 bend = default)
    {
        influence = !standing ? 0f : fade > 0f ? Mathf.MoveTowards(influence, 1f, dt / fade) : 1f;
        if (grounding) grounding.SetInfluence(influence, Reduced);
        if (torsoBend)
        {
            Vector3 offset = (torsoAxes * bend) * influence;
            torsoBend.data.rotation = offset;
            torsoBend.weight = offset == Vector3.zero ? 0f : 1f;
        }
        if (weaponMount) weaponMount.SetPoseInfluence(influence, shoulder, !Reduced);
    }

    internal void Interrupt()
    {
        if (weaponMount) weaponMount.ClearKick();
        Apply(false, 0f, 0f, 0f);
    }
}
