using RPG4.Backpack.Equipment;
using UnityEngine;

// 保存一颗瞬时子弹的发射快照，自行处理首个阻挡、射手和阵营关系。
internal readonly struct HitscanBullet
{
    private readonly Transform shooter;
    private readonly int faction;
    private readonly WeaponShot shot;
    private readonly int pellet;
    private readonly Vector3 direction;

    // 固定弹丸序号和世界轨迹，命中时无需访问当前装备。
    internal HitscanBullet(Transform shooter, int faction, WeaponShot shot, int pellet, Vector3 direction)
    {
        this.shooter = shooter;
        this.faction = faction;
        this.shot = shot;
        this.pellet = pellet;
        this.direction = direction;
    }

    // 枪口受阻时使用同一接触，否则沿本颗轨迹查找最近阻挡，友方挡弹。
    internal bool TryImpact(in BulletPath path, out BulletImpact impact)
    {
        impact = default;
        if (!path.TryContact(direction, out RaycastHit hit, out Vector3 incoming))
            return false;

        if (!hit.collider.TryGetComponent(out CharacterHurtbox box) || !box.Owner ||
            !box.isActiveAndEnabled || box.Owner.Faction == faction)
            return false;

        impact = new BulletImpact(box, shooter, shot, pellet, hit.point, incoming);
        return true;
    }
}

// 固定一颗弹丸的来源、部位和世界接触，供目标按发结算。
internal readonly struct BulletImpact
{
    internal readonly CharacterHealth Target;
    internal readonly HitRegion Region;
    internal readonly Transform Shooter;
    internal readonly WeaponShot Shot;
    internal readonly int Pellet;
    internal readonly Vector3 Point, Direction;
    internal float BaseDamage => Shot.Damage;

    // 在受伤行为改变目标姿势前保存这次接触。
    internal BulletImpact(CharacterHurtbox box, Transform shooter, WeaponShot shot, int pellet,
        Vector3 point, Vector3 direction)
    {
        Target = box.Owner;
        Region = box.Region;
        Shooter = shooter;
        Shot = shot;
        Pellet = pellet;
        Point = point;
        Direction = direction;
    }
}

// 缓存同一发的准星与枪口遮挡，各颗子弹使用自己的方向查询首个接触。
internal readonly struct BulletPath
{
    private readonly PhysicsScene scene;
    private readonly CharacterRaycast query;
    private readonly Transform shooter;
    private readonly Vector3 muzzle;
    private readonly float range;
    private readonly RaycastHit? muzzleBlock;
    internal readonly Vector3 Forward;

    // 在当帧姿态上一次确定肩部到枪口的遮挡，以及从枪口观察到的准星方向。
    internal BulletPath(PhysicsScene scene, CharacterRaycast query, Pose origin, Vector3 shoulder,
        Ray sight, Transform shooter, float range)
    {
        this.scene = scene;
        this.query = query;
        this.shooter = shooter;
        this.range = range;
        muzzle = origin.position;
        Physics.SyncTransforms();
        Vector3 barrel = muzzle - shoulder;
        if (barrel.sqrMagnitude > 0f && query.TryFindHit(scene, new Ray(shoulder, barrel), barrel.magnitude,
                shooter, out RaycastHit obstruction))
        {
            muzzleBlock = obstruction;
            Forward = barrel.normalized;
            return;
        }

        muzzleBlock = null;
        Forward = origin.rotation * Vector3.forward;
        if (sight.direction.sqrMagnitude < 1e-8f) return;
        float distance = range + Vector3.Distance(sight.origin, muzzle);
        Vector3 aim = query.TryFindHit(scene, sight, distance, shooter, out RaycastHit hit)
            ? hit.point : sight.GetPoint(distance);
        Vector3 delta = aim - muzzle;
        if (Vector3.Dot(delta, Forward) > 0.001f)
            Forward = delta.normalized;
    }

    // 枪口受阻时返回真实阻挡方向，否则查询本颗子弹的散布轨迹。
    internal bool TryContact(Vector3 direction, out RaycastHit hit, out Vector3 incoming)
    {
        if (muzzleBlock.HasValue)
        {
            hit = muzzleBlock.Value;
            incoming = Forward;
            return true;
        }
        incoming = direction;
        return query.TryFindHit(scene, new Ray(muzzle, direction), range, shooter, out hit);
    }
}
