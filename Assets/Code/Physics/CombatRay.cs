using System.Collections.Generic;
using UnityEngine.Pool;
using RPG4.Backpack.Equipment;
using UnityEngine;
using UnityEngine.SceneManagement;

// 调用者为整发提供一次候选。射线只查询地图和这些身体，不查战场、网络或动画。
internal readonly struct CombatRay : System.IDisposable
{
    private readonly Player shooter;
    private readonly PhysicsScene scene;
    private readonly Vector3 muzzle;
    private readonly float radiusSquared;
    private readonly List<(Player Actor, CombatBody Body)> bodies;

    internal CombatRay(Player shooter, Vector3 muzzle, float range)
    {
        this.shooter = shooter;
        this.muzzle = muzzle;
        // 筛选根位置时给身体高度、枪管与视线起点留余量。实际命中距离仍按枪械射程限制。
        radiusSquared = (range + 4f) * (range + 4f);
        scene = shooter.gameObject.scene.GetPhysicsScene();
        bodies = ListPool<(Player, CombatBody)>.Get();
    }

    public void Dispose() => ListPool<(Player, CombatBody)>.Release(bodies);

    internal bool InRange(Vector3 position) => (position - muzzle).sqrMagnitude <= radiusSquared;

    internal void Add(Player actor, in CombatBody body) => bodies.Add((actor, body));

    // 首个阻挡可以是墙、友方或敌人。复核已有接触时排除目标自身，只查询到达该点之前的阻挡。
    private bool First(Ray ray, float range, Player skip, out Player target, out HitRegion region, out Vector3 point)
    {
        target = null;
        region = default;
        bool world = CharacterRaycast.TryWorld(scene, ray, range, out var hit);
        float distance = world ? hit.distance : range;
        foreach (var entry in bodies)
        {
            if (entry.Actor == skip || !entry.Body.Intersect(ray, ref distance, out var contact)) continue;
            region = contact;
            target = entry.Actor;
        }
        point = ray.GetPoint(distance);
        return world || target;
    }

    internal bool Clear(Vector3 from, Vector3 to, Player skip)
    {
        var delta = to - from;
        return delta.sqrMagnitude < 1e-8f ||
            !First(new Ray(from, delta), delta.magnitude, skip, out _, out _, out _);
    }

    // AI 和玩家遵守同一阻挡顺序，先肩至枪口，再沿视线求汇聚点。动画不参与 AI 弹道。
    internal BulletImpacts FireAI(in WeaponShotOrigin origin, Ray sight, in WeaponShot shot)
    {
        Physics.SyncTransforms();
        BulletImpacts impacts = default;
        Vector3 muzzle = origin.Muzzle.position;
        Vector3 barrel = muzzle - origin.Shoulder;
        if (First(new Ray(origin.Shoulder, barrel), barrel.magnitude, null, out var contact, out var region, out var point))
        {
            if (contact && contact.Faction != shooter.Faction && contact.TryGetComponent(out CharacterHealth target))
                for (int i = 0; i < shot.PelletCount; i++)
                    impacts.Add(new BulletImpact(target, region, shooter.transform, shot, i, point, barrel.normalized));
            return impacts;
        }

        First(sight, shot.Range + Vector3.Distance(muzzle, sight.origin), null, out _, out _, out Vector3 aim);
        Vector3 forward = ShotAim.Resolve(sight.direction, aim - origin.Shoulder, aim - muzzle);
        var spread = new ShotSpread(shot, forward);
        float divergence = ShotAim.Divergence(forward, sight.direction);
        for (int i = 0; i < shot.PelletCount; i++)
        {
            Vector3 direction = spread.Next();
            if (!First(new Ray(muzzle, direction), shot.Range, null, out var victim, out region, out point) ||
                !victim || victim.Faction == shooter.Faction || !victim.TryGetComponent(out CharacterHealth health) ||
                !ShotAim.AllowsContact(divergence, Vector3.Distance(muzzle, point), forward, direction,
                    ShotAim.SpreadDot(shot.SpreadDegrees))) continue;
            impacts.Add(new BulletImpact(health, region, shooter.transform, shot, i, point, direction));
        }
        return impacts;
    }
}
