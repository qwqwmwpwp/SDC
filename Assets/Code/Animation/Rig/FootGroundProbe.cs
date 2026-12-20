using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// 在主线程采样角色所在物理场景，独立维护每只支撑脚的有效地面。
[Serializable]
public sealed class FootGroundProbe
{
    internal const float FlatNormalY = 0.99999f;
    [SerializeField] private LayerMask groundLayers = Physics.DefaultRaycastLayers;
    [SerializeField, Range(0f, 75f)] private float maxSlope = 55f;
    [SerializeField, Min(0f)] private float maxHeightChange = 0.35f;
    [SerializeField, Min(0f)] private float planeTolerance = 0.025f;
    [SerializeField, Min(0f)] private float maxSampleDrift = 0.09f;
    [SerializeField, Min(0f)] private float maxPlantCorrection = 0.075f; // 承重时允许修正的水平滑移，单位米。
    [SerializeField, Range(0f, 0.02f)] private float soleClearance; // 鞋底采样点与蒙皮最低点的余量，单位米。
    [SerializeField, Min(0f)] private float maxPelvisDrop = 0.18f;
    [SerializeField, Min(0.01f)] private float maxPelvisAdjustSpeed = 1f; // 骨盆下降和回升共用的速度上限，单位为米/秒。
    [SerializeField, Min(0f)] private float pelvisResponse = 0.04f; // 回正时间常数（秒），落脚下降时减半。
    [SerializeField, Min(0f)] private float uphillLeadTime = 0.08f; // 按实际爬升速度为后脚预留的伸展时间（秒）。
    [SerializeField, Min(0.001f)] private float surfaceFadeTime = 0.08f;

    private RaycastHit[] hits = new RaycastHit[8];
    private Vector3 previousPosition;
    private Quaternion previousRotation;
    private int lastFrame = -1;

    // 重新建图时清除上次求值的时空基准。
    internal void Bind()
    {
        lastFrame = -1;
    }

    // 更新地面样本与骨盆参数，在采样中断或角色瞬移时清除历史补偿。
    internal void Prepare(NativeArray<GroundFootFrame> frames, ref GroundPelvisState pelvis, ref FootGroundingData data)
    {
        Transform root = data.capsule.transform;
        Vector3 movement = root.position - previousPosition;
        bool continuous = Time.frameCount == lastFrame + 1 &&
            movement.sqrMagnitude < 0.25f &&
            Quaternion.Angle(root.rotation, previousRotation) < 60f;
        previousPosition = root.position;
        previousRotation = root.rotation;
        lastFrame = Time.frameCount;
        pelvis.maxAdjustSpeed = Mathf.Max(0.01f, maxPelvisAdjustSpeed);
        pelvis.response = pelvisResponse;
        if (!continuous || !data.sampling || frames[0].generation != data.generation)
            pelvis.appliedDrop = 0f;
        var scene = root.gameObject.scene.GetPhysicsScene();
        var bounds = data.capsule.bounds;
        float baseY = bounds.min.y;
        float radius = Mathf.Min(bounds.extents.x, bounds.extents.z) * 0.9f;
        Vector3 origin = new Vector3(bounds.center.x, baseY + radius + 0.08f, bounds.center.z);
        float minUp = Mathf.Cos(maxSlope * Mathf.Deg2Rad);
        RaycastHit ground = default;
        bool grounded = data.sampling && data.capsule.enabled && radius > 0f &&
            Cast(scene, root, origin, radius, 0.16f, minUp, float.PositiveInfinity, out ground);
        // 上坡时根节点不断抬高。两脚交接时保留一段伸展余量，避免后脚蹬地前腿已伸直。
        bool slope = grounded && ground.normal.y < FlatNormalY;
        pelvis.uphillDrop = slope && continuous && Time.deltaTime > 1e-5f
            ? Mathf.Clamp(movement.y * uphillLeadTime / Time.deltaTime, 0f, maxPelvisDrop) : 0f;
        float fadeStep = Time.deltaTime / Mathf.Max(0.001f, surfaceFadeTime);

        for (int side = 0; side < 2; ++side)
        {
            var frame = frames[side];
            if (grounded && continuous && frame.captured && frame.generation == data.generation)
            {
                // 物理查询先于本帧动画。摆动脚按上一段的世界速度预采，承重脚沿用接触点。
                Vector3 anchor = frame.sole.anchor +
                    Vector3.Lerp(frame.velocity * Time.deltaTime, frame.plantOffset, frame.contact);
                bool found = Sample(scene, root, anchor, baseY, minUp, data.singlePoint, fadeStep, ref frame);
                frame.surfaceWeight = Mathf.MoveTowards(frame.surfaceWeight, found ? 1f : 0f, fadeStep);
            }
            else
                frame = default;
            // 急转时单脚可能跨出采样范围。只在同一坡面上沿用胶囊法线，避免把坡延伸到相邻台阶。
            frame.groundPoint = ground.point;
            frame.groundNormal = ground.normal;
            if (slope && frame.captured && (frame.surfaceId != ground.colliderInstanceID ||
                Vector3.Dot(ground.normal, frame.normal) < 0.99f ||
                Mathf.Abs(frame.SurfaceY(ground.point) - ground.point.y) > planeTolerance))
                frame.groundNormal = Vector3.up;
            frame.baseY = baseY;
            frame.maxHeight = maxHeightChange;
            frame.clearance = soleClearance;
            frame.maxDrop = maxPelvisDrop;
            frame.maxDrift = maxSampleDrift;
            frame.captured = false;
            frame.generation = data.generation;
            frames[side] = frame;
        }
    }

    // 摆动和远景只查主点。接触开始后近景再采三点，首次触地仍可使用主点法线。
    private bool Sample(PhysicsScene scene, Transform root, Vector3 anchor, float baseY, float minUp,
        bool singlePoint, float fadeStep, ref GroundFootFrame frame)
    {
        if (!ProbePoint(scene, root, anchor, baseY, minUp, out var a))
        {
            frame.surfaceId = 0;
            frame.plantLimit = 0f;
            if (Mathf.Abs(frame.queriedAnchor.y - baseY) > maxHeightChange) frame.surfaceWeight = 0f;
            return false;
        }
        Vector3 point = a.point;
        // 盒体已有精确面法线，近乎水平的主点也无需根据邻近的小高差倾斜鞋底。
        Vector3 normal = singlePoint || frame.contact <= 0f || a.normal.y >= FlatNormalY || a.collider is BoxCollider
            ? a.normal : SampleNormal(scene, root, frame.sole, baseY, minUp, a);
        frame.plantLimit = 0f;
        if (frame.contact > 0f && frame.surfaceWeight > 0f && frame.InRange(point))
        {
            // 同一网格也可能包含多级台阶。跨面时松开旧接触点，短暂过渡到新平面。
            float previousY = frame.SurfaceY(point);
            if (Mathf.Abs(previousY - point.y) > planeTolerance || Vector3.Dot(frame.normal, normal) < 0.9f)
            {
                float blend = 1f - Mathf.Exp(-3f * fadeStep);
                point.y = Mathf.Lerp(previousY, point.y, blend);
                normal = Vector3.Lerp(frame.normal, normal, blend).normalized;
            }
            else if (frame.surfaceId == a.colliderInstanceID && !a.rigidbody)
                frame.plantLimit = Mathf.Min(maxPlantCorrection, maxSampleDrift);
        }
        frame.surfaceId = a.colliderInstanceID;
        frame.normal = normal;
        frame.queriedAnchor = point;
        return true;
    }

    // 以同一平面上的前掌、脚尖与外侧命中拟合坡向，退化时沿用主点法线。
    private Vector3 SampleNormal(PhysicsScene scene, Transform root, SolePoints p, float baseY, float minUp, RaycastHit a)
    {
        Vector3 shift = a.point - p.anchor;
        if (!ProbePoint(scene, root, p.outside + shift, baseY, minUp, out var side) || !SamePlane(a, side))
            return a.normal;
        bool b = ProbePoint(scene, root, p.forefoot + shift, baseY, minUp, out var front) && SamePlane(a, front);
        bool c = ProbePoint(scene, root, p.toe + shift, baseY, minUp, out var toe) && SamePlane(a, toe);
        if (!b && !c) return a.normal;
        Vector3 along = b ? (front.point - a.point).normalized : Vector3.zero;
        if (c) along += (toe.point - a.point).normalized;
        Vector3 fitted = Vector3.Cross(along, side.point - a.point).normalized;
        if (fitted.y < 0f) fitted = -fitted;
        return fitted.y >= minUp && Vector3.Dot(fitted, a.normal) >= 0.9f ? fitted : a.normal;
    }

    // 四个关键点均由胶囊底部水平面以上一米垂直投射。
    private bool ProbePoint(PhysicsScene scene, Transform root, Vector3 point, float baseY, float minUp,
        out RaycastHit hit)
    {
        point.y = baseY + 1f;
        return Cast(scene, root, point, 0f, 1f + maxHeightChange, minUp, baseY + maxHeightChange, out hit);
    }

    // 通过面法线和相对主平面的残差剔除同向但不同高的台阶。
    private bool SamePlane(RaycastHit anchor, RaycastHit hit) =>
        Vector3.Dot(anchor.normal, hit.normal) >= 0.9f &&
        Mathf.Abs(Vector3.Dot(anchor.normal, hit.point - anchor.point)) <= planeTolerance;

    // 在同一物理场景取最近可站立外部表面，缓冲区满时扩大以免遗漏近处命中。
    private bool Cast(PhysicsScene scene, Transform root, Vector3 origin, float radius, float distance,
        float minUp, float highestSurface, out RaycastHit nearest)
    {
        int count;
        while (true)
        {
            count = radius > 0f
                ? scene.SphereCast(origin, radius, Vector3.down, hits, distance, groundLayers, QueryTriggerInteraction.Ignore)
                : scene.Raycast(origin, Vector3.down, hits, distance, groundLayers, QueryTriggerInteraction.Ignore);
            if (count < hits.Length)
                break;
            Array.Resize(ref hits, hits.Length * 2);
        }
        nearest = default;
        float closest = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var hit = hits[i];
            if (hit.distance >= closest || hit.point.y > highestSurface ||
                hit.normal.y < minUp || hit.collider.transform.IsChildOf(root))
                continue;
            nearest = hit;
            closest = hit.distance;
        }
        return closest < float.PositiveInfinity;
    }
}
