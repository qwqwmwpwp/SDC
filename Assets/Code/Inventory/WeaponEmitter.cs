using System;
using RPG4.Backpack.Equipment;
using UnityEngine;

// 为成功提交的每一发生成独立弹丸，等整发查询结束后再对各角色登记待结算影响。
internal sealed class WeaponEmitter
{
    private readonly CharacterRaycast query = new CharacterRaycast();

    // 按发射参数生成弹丸，并把该发的枪口效果只播放一次。
    internal void Fire(PhysicsScene scene, WeaponShotOrigin origin, Ray sight, Transform shooter, int faction, WeaponShot shot)
    {
        // 动画已移动骨骼上的受击区，本发的所有弹丸共用这次姿势同步。
        Physics.SyncTransforms();
        var path = new BulletPath(scene, query, origin.Muzzle, origin.Shoulder, sight, shooter, shot.Range);
        float cone = Mathf.Cos(Mathf.Clamp(shot.SpreadDegrees, 0f, 90f) * Mathf.Deg2Rad);
        var random = cone < 1f
            ? new System.Random(unchecked(shot.WeaponId.GetHashCode() * 397 ^ shot.Sequence.GetHashCode())) : null;
        Quaternion rotation = Quaternion.LookRotation(path.Forward);
        var impacts = new BulletImpacts();
        for (int i = 0; i < shot.PelletCount; i++)
        {
            Vector3 direction = random == null ? path.Forward : Scatter(random, cone, rotation);
            var bullet = new HitscanBullet(shooter, faction, shot, i, direction);
            if (bullet.TryImpact(path, out BulletImpact impact))
                impacts.Add(impact);
        }

        try { origin.Effects.Play(origin.Muzzle); }
        catch (Exception error) { Debug.LogException(error, shooter); }

        impacts.Record();
    }

    // 在给定散布半角内为本颗弹丸采样一个方向。
    private static Vector3 Scatter(System.Random random, float cone, Quaternion rotation)
    {
        float z = Mathf.Lerp(1f, cone, (float)random.NextDouble());
        float radius = Mathf.Sqrt(1f - z * z);
        float angle = (float)random.NextDouble() * 2f * Mathf.PI;
        return rotation * new Vector3(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle), z);
    }
}
