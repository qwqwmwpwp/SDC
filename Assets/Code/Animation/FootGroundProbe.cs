using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// 在主线程采样角色所在物理场景，独立维护每只支撑脚的有效地面。
[Serializable]
public sealed class FootGroundProbe
{
    [SerializeField] private LayerMask groundLayers = Physics.DefaultRaycastLayers;
    [SerializeField, Range(0f, 75f)] private float maxSlope = 55f;
    [SerializeField, Min(0f)] private float maxHeightChange = 0.35f;
    [SerializeField, Min(0f)] private float planeTolerance = 0.025f;
    [SerializeField, Min(0f)] private float maxSampleDrift = 0.09f;
    [SerializeField, Min(0f)] private float maxPelvisDrop = 0.18f;
    [SerializeField, Min(0.01f)] private float maxPelvisAdjustSpeed = 1f; // 骨盆下降和回升共用的速度上限，单位为米/秒。
    [SerializeField, Min(0.001f)] private float surfaceFadeTime = 0.08f;

    private Animator animator;
    private RaycastHit[] hits = new RaycastHit[8];
    private readonly List<AnimatorClipInfo> activeClips = new List<AnimatorClipInfo>(12);
    private Vector3 previousPosition;
    private Quaternion previousRotation;
    private int lastFrame = -1;

    // 重新建图时清除上次求值的时空基准。
    internal void Bind(Animator model)
    {
        animator = model;
        lastFrame = -1;
    }

    // 更新地面样本与骨盆参数，在采样中断或角色瞬移时清除历史补偿。
    internal void Prepare(NativeArray<GroundFootFrame> frames, ref GroundPelvisState pelvis, ref FootGroundingData data)
    {
        Transform root = data.capsule.transform;
        bool continuous = Time.frameCount == lastFrame + 1 &&
            (root.position - previousPosition).sqrMagnitude < 0.25f &&
            Quaternion.Angle(root.rotation, previousRotation) < 60f;
        previousPosition = root.position;
        previousRotation = root.rotation;
        lastFrame = Time.frameCount;
        pelvis.maxAdjustSpeed = Mathf.Max(0.01f, maxPelvisAdjustSpeed);
        if (!continuous || !data.sampling || frames[0].generation != data.generation)
            pelvis.appliedDrop = 0f;
        var scene = root.gameObject.scene.GetPhysicsScene();
        var bounds = data.capsule.bounds;
        float baseY = bounds.min.y;
        float radius = Mathf.Min(bounds.extents.x, bounds.extents.z) * 0.9f;
        Vector3 origin = new Vector3(bounds.center.x, baseY + radius + 0.08f, bounds.center.z);
        float minUp = Mathf.Cos(maxSlope * Mathf.Deg2Rad);
        bool grounded = data.sampling && data.capsule.enabled && radius > 0f &&
            Cast(scene, root, origin, radius, 0.16f, minUp, float.PositiveInfinity, out _);
        Vector2 contact = grounded ? data.contacts.Read(animator, activeClips) : Vector2.zero;

        for (int side = 0; side < 2; ++side)
        {
            var frame = frames[side];
            frame.worldToCharacter = root.worldToLocalMatrix;
            frame.contact = Mathf.Clamp01(contact[side]);
            frame.maxDrop = maxPelvisDrop;
            frame.maxDrift = maxSampleDrift;
            if (grounded && continuous && frame.captured && frame.generation == data.generation)
            {
                var points = frame.localSample.TransformBy(root.localToWorldMatrix);
                bool found = Sample(scene, root, points, baseY, minUp, ref frame);
                frame.surfaceWeight = Mathf.MoveTowards(frame.surfaceWeight, found ? 1f : 0f,
                    Time.deltaTime / Mathf.Max(0.001f, surfaceFadeTime));
            }
            else
                frame.surfaceWeight = 0f;
            frame.captured = false;
            frame.generation = data.generation;
            frames[side] = frame;
        }
    }

    // 以 A 的命中高度减去胶囊底部高度，B、C、D 只参与坡向计算。
    private bool Sample(PhysicsScene scene, Transform root, SolePoints p, float baseY, float minUp,
        ref GroundFootFrame frame)
    {
        if (!ProbePoint(scene, root, p.anchor, baseY, minUp, out var a))
            return false;
        bool b = ProbePoint(scene, root, p.forefoot, baseY, minUp, out var front) && SamePlane(a, front);
        bool c = ProbePoint(scene, root, p.toe, baseY, minUp, out var toe) && SamePlane(a, toe);
        bool d = ProbePoint(scene, root, p.outside, baseY, minUp, out var side) && SamePlane(a, side);
        Vector3 normal = a.normal;
        if (d && (b || c))
        {
            Vector3 along = b ? (front.point - a.point).normalized : Vector3.zero;
            if (c)
                along += (toe.point - a.point).normalized;
            Vector3 fitted = Vector3.Cross(along, side.point - a.point).normalized;
            if (fitted.y < 0f)
                fitted = -fitted;
            if (fitted.y >= minUp && Vector3.Dot(fitted, a.normal) >= 0.9f)
                normal = fitted;
        }
        frame.heightOffset = a.point.y - baseY;
        frame.normal = normal;
        frame.queriedWorld = p;
        return true;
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
