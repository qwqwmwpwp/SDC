using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using UnityEngine;

// 为同一发生成独立弹丸，查询本身不改变角色生命或播放效果。
internal sealed class WeaponEmitter
{
    private readonly CharacterRaycast query = new CharacterRaycast();
    private int shotFrame = -1;
    private ItemId shotWeapon;
    private bool blocked;

    // 抵肩后的预览只查询枪管。已开火时读取本帧这一发的结果，避免受击或死亡后重查得到不同提示。
    internal bool IsMuzzleBlocked(PhysicsScene scene, in WeaponShotOrigin origin, Transform shooter, int faction)
    {
        if (shotFrame == Time.frameCount && shotWeapon == origin.WeaponId) return blocked;
        return query.TryFindMuzzleBlock(scene, origin.Shoulder, origin.Muzzle.position, shooter, out var hit)
            && BlocksShot(hit, faction);
    }

    // 枪管直接接触敌方受击区仍能命中；墙体和友方才显示受阻。
    private static bool BlocksShot(in RaycastHit hit, int faction) =>
        !hit.collider.TryGetComponent(out CharacterHurtbox box) || !box.Owner || box.Owner.Faction == faction;

    // 返回本发的实际轨迹和命中，保留每颗弹丸在整发中的序号。
    internal BulletImpacts Trace(PhysicsScene scene, WeaponShotOrigin origin, Ray sight, Transform shooter, int faction,
        WeaponShot shot, List<BulletImpact> contacts, out Vector3 forward)
    {
        var path = new BulletPath(scene, query, origin.Muzzle, origin.Shoulder, sight, shooter, shot.Range);
        shotFrame = Time.frameCount;
        shotWeapon = origin.WeaponId;
        blocked = path.MuzzleBlock is RaycastHit hit && BlocksShot(hit, faction);
        forward = path.Forward;
        var spread = new ShotSpread(shot, forward);
        var impacts = new BulletImpacts();
        for (int i = 0; i < shot.PelletCount; i++)
        {
            Vector3 direction = spread.Next();
            var bullet = new HitscanBullet(shooter, faction, shot, i, direction);
            if (!bullet.TryImpact(path, out BulletImpact impact)) continue;
            if (contacts == null) impacts.Add(impact);
            else contacts.Add(impact);
        }

        return impacts;
    }
}

// 枪号与弹序固定本发散布。预测、主机复核和 AI 都按弹丸原顺序取样，空弹道也占一个序号。
internal readonly struct ShotSpread
{
    private readonly System.Random random;
    private readonly float cone;
    private readonly Quaternion rotation;
    private readonly Vector3 forward;

    internal ShotSpread(in WeaponShot shot, Vector3 forward)
    {
        this.forward = forward;
        cone = Mathf.Cos(Mathf.Clamp(shot.SpreadDegrees, 0f, 90f) * Mathf.Deg2Rad);
        random = cone < 1f
            ? new System.Random(unchecked(shot.WeaponId.GetHashCode() * 397 ^ shot.Sequence.GetHashCode())) : null;
        rotation = Quaternion.LookRotation(forward);
    }

    internal Vector3 Next()
    {
        if (random == null) return forward;
        float z = Mathf.Lerp(1f, cone, (float)random.NextDouble());
        float radius = Mathf.Sqrt(1f - z * z);
        float angle = (float)random.NextDouble() * 2f * Mathf.PI;
        return rotation * new Vector3(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle), z);
    }
}
