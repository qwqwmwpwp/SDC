using UnityEngine;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;

// 同一份逻辑姿态供当前帧和回查使用。确认在射程内之后才展开旋转和部位标定。
internal readonly struct CombatPose
{
    internal readonly Vector3 Feet;
    private readonly float yaw;
    private readonly BodyProgress progress;

    internal CombatPose(Vector3 feet, float yaw, in BodyProgress progress)
    {
        Feet = feet;
        this.yaw = yaw;
        this.progress = progress;
    }

    internal CombatBody Body(Player actor) => new CombatBody(Feet, yaw, progress, actor.GaitSettings);
}

// 以脚底根节点和受控阶段构造逻辑身体。查询按射线临时计算，无需生成物理对象或改动实时骨骼。
internal readonly struct CombatBody
{
    internal readonly Vector3 Feet;
    private readonly float tilt;
    internal readonly Vector3 Pivot;
    internal readonly Quaternion Rotation;
    private readonly CharacterAnimationSet.InjuryTracks tracks;
    private readonly float phase;
    internal const float Waist = 0.92f;

    internal CombatBody(Vector3 feet, float yaw, in BodyProgress progress, CharacterAnimationSet settings)
    {
        Feet = feet;
        float fall = Mathf.Clamp01(progress.FallFraction ?? 0f);
        tilt = progress.FaceDown ? fall : -fall;
        Pivot = feet + Vector3.up * Mathf.Lerp(Waist, .25f, fall);
        Rotation = Quaternion.Euler(tilt * 90f, yaw, 0f);
        phase = progress.Stage == BodyStage.GettingUp ? 1f - fall : fall;
        tracks = progress.Stage != BodyStage.Standing && settings ? settings.TracksFor(progress) : default;
    }

    internal static CombatBody Current(Player actor) =>
        new CombatBody(actor.InteractionPosition, actor.transform.eulerAngles.y, actor.BodyProgress, actor.GaitSettings);

    // AI 用肩部附近的观察线构造枪口，远端玩家仅用作合法范围参考。
    internal static WeaponShotOrigin ShoulderPose(FirearmRuntime gun, Vector3 feet, float yaw, Vector3 sight)
    {
        var shoulder = feet + Vector3.up * 1.36f;
        var rotation = Quaternion.LookRotation(sight);
        var device = gun.Item.Assembly.GetChild(ItemAssemblySlots.Muzzle);
        float extension = device?.GetFragment<AttachmentDefinitionFragment>()?.MuzzleExtension ?? 0f;
        var muzzle = shoulder + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0.16f, 0.06f, 0f) +
            sight * (gun.Item.WeaponState.Definition.ShoulderToMuzzle + extension);
        return new WeaponShotOrigin(gun.ItemId, new Pose(muzzle, rotation), shoulder, default);
    }

    // 站立空间以脚底为原点，位于相同位置的简化外观也使用这些尺寸。保持部位稀疏编号。
    internal static readonly HitRegion[] Regions =
    {
        HitRegion.Head, HitRegion.Chest, HitRegion.Abdomen, HitRegion.LeftArm, HitRegion.RightArm,
        HitRegion.LeftLeg, HitRegion.RightLeg
    };

    internal static Bounds Shape(HitRegion region) => region switch
    {
        HitRegion.Head => new Bounds(Vector3.up * 1.66f, new Vector3(.29f, .32f, .29f)),
        HitRegion.Chest => new Bounds(Vector3.up * 1.31f, new Vector3(.4f, .46f, .4f)),
        HitRegion.Abdomen => new Bounds(Vector3.up * .96f, new Vector3(.34f, .37f, .34f)),
        HitRegion.LeftArm or HitRegion.RightArm =>
            new Bounds(new Vector3(region == HitRegion.LeftArm ? -.25f : .25f, 1.16f, 0f),
                new Vector3(.14f, .64f, .14f)),
        HitRegion.LeftLeg or HitRegion.RightLeg =>
            new Bounds(new Vector3(region == HitRegion.LeftLeg ? -.1f : .1f, .42f, 0f),
                new Vector3(.18f, .84f, .18f)),
        _ => default
    };

    internal Vector3 Local(Vector3 point) => Quaternion.Inverse(Rotation) * (point - Pivot) + Vector3.up * Waist;

    // 只替换超差部位的中心，尺寸和判定余量不随动作放宽。卧地沿用倒下末帧。
    internal Bounds Zone(HitRegion region)
    {
        Bounds zone = Shape(region);
        if (tracks.parts != null)
            foreach (var part in tracks.parts)
            {
                if (part.region != region) continue;
                var samples = part.centers;
                float index = phase * (samples.Length - 1);
                int lower = Mathf.Min((int)index, samples.Length - 2);
                zone.center = Vector3.Lerp(samples[lower], samples[lower + 1], index - lower);
                break;
            }
        return zone;
    }

    // 最近身体点用于复查掩体，受击侧取原命中点在同一姿态下的横向坐标。
    internal bool Matches(HitRegion region, Vector3 point, out Vector3 nearest, out float lateral)
    {
        Bounds zone = Zone(region);
        nearest = default;
        lateral = 0f;
        if (zone.size.sqrMagnitude == 0f) return false;
        float reach = .25f;
        if (region is HitRegion.LeftArm or HitRegion.RightArm)
        {
            // 双手持枪。侧向与高度容差保持有限，仅向枪口方向扩展手臂区间。
            zone.Encapsulate(zone.max + Vector3.forward * .46f);
            reach = .32f;
        }
        else if (region is HitRegion.LeftLeg or HitRegion.RightLeg)
            reach = .41f;
        Vector3 local = Local(point);
        lateral = local.x;
        Vector3 delta = zone.ClosestPoint(local) - local;
        nearest = point + Rotation * delta;
        float vertical = .16f + .08f * Mathf.Abs(tilt);
        return Mathf.Abs(delta.y) <= vertical && delta.sqrMagnitude <= reach * reach;
    }

    // AI 与第三方挡弹都取最近的身体表面。先剔除离弹道超过包围球的角色。
    internal bool Intersect(Ray ray, ref float distance, out HitRegion region)
    {
        region = default;
        Vector3 offset = Pivot - ray.origin;
        float projection = Mathf.Clamp(Vector3.Dot(ray.direction, offset), 0f, distance);
        if ((offset - ray.direction * projection).sqrMagnitude > Mathf.Max(1.1f, tracks.radiusSquared)) return false;

        var local = new Ray(Local(ray.origin), Quaternion.Inverse(Rotation) * ray.direction);
        bool hit = false;
        foreach (var part in Regions)
        {
            var box = Zone(part);
            if (box.Contains(local.origin))
            {
                distance = 0f;
                region = part;
                return true;
            }
            if (!box.IntersectRay(local, out float t) || !(t >= 0f && t < distance)) continue;
            distance = t;
            region = part;
            hit = true;
        }
        return hit;
    }
}

#if UNITY_EDITOR
// 编辑器按运行时同一套局部坐标和容差判断哪些部位需要额外标定。
public static class CombatBodyCalibration
{
    public static bool Sample(int slot, float phase, HitRegion region, Vector3 point,
        out Vector3 center, out float radiusSquared)
    {
        var motion = (BodyTimingSlot)slot;
        var stage = motion is BodyTimingSlot.RiseBack or BodyTimingSlot.RiseFront
            ? BodyStage.GettingUp : BodyStage.Falling;
        bool front = motion is BodyTimingSlot.FallFront or BodyTimingSlot.RiseFront;
        var body = new CombatBody(Vector3.zero, 0f, new BodyProgress(stage, front, 0, phase, 1f), null);
        center = body.Local(point);
        var shape = CombatBody.Shape(region);
        // 任意两点的线性插值都在同一个包围球内，取端点中心到腰的距离再加部位半对角。
        float radius = (center - Vector3.up * CombatBody.Waist).magnitude + shape.extents.magnitude;
        radiusSquared = radius * radius;
        // AI 弹道与第三人挡弹用实际盒体。头球中心落在盒外时，中心虽可能通过
        // 客机的点位容差，沿头心的射线却可能穿过，球面也可能被误拒。
        return region == HitRegion.Head ? shape.Contains(center) : body.Matches(region, point, out _, out _);
    }
}
#endif
