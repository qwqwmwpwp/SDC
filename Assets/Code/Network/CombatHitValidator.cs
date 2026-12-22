using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using UnityEngine;
using UnityEngine.SceneManagement;

// 主机只核对客户端报告的接触。未命中的弹丸不能因主机上目标恰好移入弹道而变成命中。
internal sealed class CombatHitValidator
{
    private readonly CharacterRaycast query = new CharacterRaycast();
    private readonly List<CharacterHurtbox> boxes = new List<CharacterHurtbox>();

    // 使用早于开火物理步的核准视向。摄像机转向独立于身体，不能用刚体转速硬限甩枪。
    internal static bool PlausibleAim(Vector3 priorAim, float elapsed, in WeaponShotOrigin pose,
        in CombatShotRequest request, double age)
    {
        if (!(Mathf.Abs(request.Sight.sqrMagnitude - 1f) < 0.001f &&
            Mathf.Abs(request.Forward.sqrMagnitude - 1f) < 0.001f &&
            Mathf.Abs(request.Motion.Aim.sqrMagnitude - 1f) < 0.001f &&
            Vector3.Dot(request.Motion.Aim, request.Sight) >= 0.98f)) return false;

        // 延迟或丢包时放宽视线转角。急转还可由主机已求值的枪管朝向佐证。
        float gap = Mathf.Clamp(Mathf.Max(elapsed, (float)age), 0f, 0.2f);
        float facing = Vector3.Dot(priorAim, request.Sight);
        float minFacing = Mathf.Cos((50f + gap * 500f) * Mathf.Deg2Rad);
        if (facing < minFacing && Vector3.Dot(pose.Muzzle.rotation * Vector3.forward, request.Sight) < 0.8f)
            return false;

        Vector3 barrel = request.Muzzle - pose.Shoulder;
        float muzzleMargin = 1.1f + Mathf.Max(0f, 0.5f - facing) * 0.65f;
        return Vector3.Dot(barrel, request.Sight) > -0.1f &&
            Vector3.Dot(request.Sight, request.Forward) >= 0.4f &&
            Vector3.Distance(request.Muzzle, pose.Muzzle.position) <= muzzleMargin &&
            barrel.magnitude <= Vector3.Distance(pose.Muzzle.position, pose.Shoulder) + 0.7f;
    }

    internal BulletImpacts Validate(OnlineSession session, CharacterHealth shooter, in WeaponShotOrigin pose,
        in CombatShotRequest request, in WeaponShot shot, double age)
    {
        BulletImpacts impacts = default;
        bool hasHit = false;
        foreach (var hit in request.Pellets)
            if (hit.Target != 0) { hasHit = true; break; }
        if (!hasHit) return impacts;

        Physics.SyncTransforms();
        Transform source = shooter.transform;
        PhysicsScene scene = source.gameObject.scene.GetPhysicsScene();
        Vector3 barrel = request.Muzzle - pose.Shoulder;
        RaycastHit obstruction = default;
        bool blocked = barrel.sqrMagnitude > 0f && query.TryFindHit(scene, new Ray(pose.Shoulder, barrel),
            barrel.magnitude, source, out obstruction);
        // 只约束弹丸落在真实武器的散布锥内，不重新抽样，也不要求当前骨骼重现历史姿态。
        float minDot = Mathf.Cos((shot.SpreadDegrees + 0.5f) * Mathf.Deg2Rad);
        float divergence = Vector3.Cross(request.Forward, request.Sight).magnitude;
        double maxAge = System.Math.Clamp(age + 0.18, MotionSync.IdleInterval, MotionSync.ShotHistoryWindow);
        CharacterHealth previous = null;
        for (int i = 0; i < request.Pellets.Length; i++)
        {
            var claim = request.Pellets[i];
            if (claim.Target == 0) continue;
            var victim = session.Find(claim.Target);
            var target = victim?.Actor;
            if (!target || !target.isActiveAndEnabled || target.IsDead || target.transform == source ||
                target.gameObject.scene != source.gameObject.scene || !target.TryGetComponent(out CharacterHealth health) ||
                !health.isActiveAndEnabled || health.Faction == shooter.Faction ||
                !victim.TryHitDisplacement(claim, maxAge, out var displacement)) continue;

            Vector3 delta = claim.Point - request.Muzzle;
            float distance = delta.magnitude;
            if (!(distance <= shot.Range + 0.01f)) continue;
            Vector3 direction = blocked ? barrel.normalized : delta.normalized;
            if (blocked)
            {
                // 枪口已穿过阻挡时只能命中肩部到枪口之间实际挡住枪管的目标。
                if (!BelongsTo(obstruction, health) || Vector3.Distance(obstruction.point, claim.Point) > 0.35f) continue;
            }
            else
            {
                // 枪口与肩视角有横向偏移，近处可有较大夹角，远处仍应接近同一瞄准线。
                if (divergence * distance > 1.25f + 0.03f * distance ||
                    distance < 0.0001f || Vector3.Dot(request.Forward, direction) < minDot) continue;
                if (query.TryFindHit(scene, new Ray(request.Muzzle, direction), distance, source, out var hit) &&
                    !BelongsTo(hit, health)) continue;
            }

            if (previous != health)
            {
                health.GetComponentsInChildren(false, boxes);
                previous = health;
            }
            // 移动靶在回传期间可能已经跑出一个身位。仅平移命中点到当前部位空间，
            // 遮挡仍在射手实际看到的位置查，既不改世界姿态，也不扩大部位容差。
            Vector3 contact = claim.Point + displacement;
            CharacterHurtbox region = FindRegion(health, claim.Region, contact, out Vector3 nearest);
            if (!region) continue;
            nearest -= displacement;
            // 目标接近墙角时容差不能跨越墙面或第三方身体。
            Vector3 end = nearest - (blocked ? pose.Shoulder : request.Muzzle);
            if (end.sqrMagnitude > 0f && (nearest - claim.Point).sqrMagnitude > 0.0001f &&
                query.TryFindHit(scene, new Ray(blocked ? pose.Shoulder : request.Muzzle, end), end.magnitude,
                    source, out var cover) && !BelongsTo(cover, health)) continue;
            impacts.Add(new BulletImpact(region, source, shot, i, contact, direction));
        }
        boxes.Clear();
        return impacts;
    }

    private static bool BelongsTo(RaycastHit hit, CharacterHealth target) =>
        hit.collider.TryGetComponent(out CharacterHurtbox box) && box.Owner == target;

    // 按声明部位实际碰撞体的最近点衡量网络时差，横向移动余量大于垂直部位误差。
    private CharacterHurtbox FindRegion(CharacterHealth target, byte region, Vector3 point, out Vector3 nearest)
    {
        foreach (var box in boxes)
        {
            if (!box.isActiveAndEnabled || box.Owner != target || (byte)box.Region != region ||
                !box.TryGetComponent(out Collider shape) || !shape.enabled) continue;
            nearest = shape.ClosestPoint(point);
            Vector3 error = nearest - point;
            if (Mathf.Abs(error.y) <= 0.18f && error.sqrMagnitude <= 0.6f * 0.6f) return box;
        }
        nearest = default;
        return null;
    }
}
