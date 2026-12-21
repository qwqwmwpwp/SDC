using RPG4.Backpack.Equipment;
using UnityEngine;

// 为同一发生成独立弹丸，查询本身不改变角色生命或播放效果。
internal sealed class WeaponEmitter
{
    private readonly CharacterRaycast query = new CharacterRaycast();

    // 客户端按弹丸下标填报，未命中保留空位。主机本地射击直接汇总同目标接触。
    internal BulletImpacts Trace(PhysicsScene scene, WeaponShotOrigin origin, Ray sight, Transform shooter, int faction,
        WeaponShot shot, CombatContact[] claims, out Vector3 forward)
    {
        var path = new BulletPath(scene, query, origin.Muzzle, origin.Shoulder, sight, shooter, shot.Range);
        forward = path.Forward;
        float cone = Mathf.Cos(Mathf.Clamp(shot.SpreadDegrees, 0f, 90f) * Mathf.Deg2Rad);
        var random = cone < 1f
            ? new System.Random(unchecked(shot.WeaponId.GetHashCode() * 397 ^ shot.Sequence.GetHashCode())) : null;
        Quaternion rotation = Quaternion.LookRotation(path.Forward);
        var impacts = new BulletImpacts();
        for (int i = 0; i < shot.PelletCount; i++)
        {
            Vector3 direction = random == null ? path.Forward : Scatter(random, cone, rotation);
            var bullet = new HitscanBullet(shooter, faction, shot, i, direction);
            if (!bullet.TryImpact(path, out BulletImpact impact)) continue;
            if (claims == null) impacts.Add(impact);
            else if (impact.Target.TryGetComponent(out Player target))
                claims[i] = target.DescribeContact(impact);
        }

        return impacts;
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
