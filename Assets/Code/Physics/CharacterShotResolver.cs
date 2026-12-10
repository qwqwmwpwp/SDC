using System;
using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;

// 保存扣弹前最终求值后的武器世界姿势和本发使用的表现资源。
internal readonly struct CharacterShotOrigin
{
    // 固定枪口、躯干处的阻挡检测起点和武器视听资源。
    internal CharacterShotOrigin(ItemId weaponId, Pose muzzle, Vector3 shoulder, WeaponShotEffects effects)
    {
        WeaponId = weaponId;
        Muzzle = muzzle;
        Shoulder = shoulder;
        Effects = effects;
    }

    internal ItemId WeaponId { get; }
    internal Pose Muzzle { get; }
    internal Vector3 Shoulder { get; }
    internal WeaponShotEffects Effects { get; }
}

// 为单个角色结算已成功扣弹的本地射击，并按武器身份过滤重复提交。
internal sealed class CharacterShotResolver
{
    private readonly Dictionary<ItemId, ulong> resolvedSequences = new Dictionary<ItemId, ulong>();
    private RaycastHit[] hits = new RaycastHit[8];

    // 固定整发的命中结果后播放一次枪口反馈，再通知各命中物体。
    internal bool Resolve(WeaponShot shot, CharacterShotOrigin origin, Ray aimRay, Transform shooter)
    {
        if (!shot.WeaponId.IsValid || shot.WeaponId != origin.WeaponId ||
            shot.Sequence == 0 || !shooter || shot.PelletCount <= 0 ||
            resolvedSequences.TryGetValue(shot.WeaponId, out ulong sequence) && sequence >= shot.Sequence)
            return false;

        // 先消费身份，防止视听或受击回调重复提交本发。
        resolvedSequences[shot.WeaponId] = shot.Sequence;
        Physics.SyncTransforms();
        PhysicsScene scene = shooter.gameObject.scene.GetPhysicsScene();
        var impacts = new CharacterShotHit[shot.PelletCount];
        Vector3 barrel = origin.Muzzle.position - origin.Shoulder;
        float barrelLength = barrel.magnitude;
        Vector3 barrelDirection = barrelLength > 0f ? barrel / barrelLength : Vector3.zero;
        if (barrelLength > 0f && TryFindHit(scene, new Ray(origin.Shoulder, barrelDirection), barrelLength,
                shooter, out RaycastHit obstruction))
        {
            for (int pellet = 0; pellet < impacts.Length; pellet++)
                impacts[pellet] = new CharacterShotHit(shot, shooter, pellet, barrelDirection, obstruction, true);
        }
        else
        {
            Vector3 center = ResolveDirection(scene, origin.Muzzle, aimRay, shot.Range, shooter);
            float coneLimit = Mathf.Cos(Mathf.Clamp(shot.SpreadDegrees, 0f, 90f) * Mathf.Deg2Rad);
            var random = new System.Random(unchecked(shot.WeaponId.GetHashCode() * 397 ^ shot.Sequence.GetHashCode()));
            Quaternion coneRotation = Quaternion.LookRotation(center);
            for (int pellet = 0; pellet < impacts.Length; pellet++)
            {
                Vector3 direction = coneLimit < 1f ? SampleCone(random, coneLimit, coneRotation) : center;
                if (TryFindHit(scene, new Ray(origin.Muzzle.position, direction), shot.Range, shooter, out RaycastHit hit))
                    impacts[pellet] = new CharacterShotHit(shot, shooter, pellet, direction, hit, false);
            }
        }

        try
        {
            origin.Effects.Play(origin.Muzzle);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, shooter);
        }

        foreach (CharacterShotHit impact in impacts)
            impact.NotifyReceiver();
        return true;
    }

    // 用同帧观察线选择收束点，枪口在目标前方时保持最终武器朝向。
    private Vector3 ResolveDirection(PhysicsScene scene, Pose muzzle, Ray aimRay, float range, Transform shooter)
    {
        Vector3 forward = muzzle.rotation * Vector3.forward;
        if (aimRay.direction.sqrMagnitude < 1e-8f)
            return forward;

        float sightRange = range + Vector3.Distance(aimRay.origin, muzzle.position);
        Vector3 point = TryFindHit(scene, aimRay, sightRange, shooter, out RaycastHit hit)
            ? hit.point : aimRay.GetPoint(sightRange);
        Vector3 offset = point - muzzle.position;
        return Vector3.Dot(offset, forward) > 0.001f ? offset.normalized : forward;
    }

    // 在给定散布半角的圆锥内均匀采样一个弹丸方向。
    private static Vector3 SampleCone(System.Random random, float coneLimit, Quaternion rotation)
    {
        float z = Mathf.Lerp(1f, coneLimit, (float)random.NextDouble());
        float radius = Mathf.Sqrt(1f - z * z);
        float azimuth = (float)random.NextDouble() * 2f * Mathf.PI;
        return rotation * new Vector3(radius * Mathf.Cos(azimuth), radius * Mathf.Sin(azimuth), z);
    }

    // 返回射线上的最近实体表面；当最近结果属于射手时，继续检查后方的所有候选。
    private bool TryFindHit(PhysicsScene scene, Ray ray, float distance, Transform shooter, out RaycastHit nearest)
    {
        if (!scene.Raycast(ray.origin, ray.direction, out nearest, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return false;
        if (!nearest.collider.transform.IsChildOf(shooter))
            return true;

        int count = scene.Raycast(ray.origin, ray.direction, hits, distance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        while (count == hits.Length)
        {
            Array.Resize(ref hits, hits.Length * 2);
            count = scene.Raycast(ray.origin, ray.direction, hits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        }

        nearest = default;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (hit.distance <= distance && !hit.collider.transform.IsChildOf(shooter))
            {
                nearest = hit;
                distance = hit.distance;
            }
        }
        return nearest.collider != null;
    }
}
