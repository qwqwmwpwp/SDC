using System.Collections.Generic;
using UnityEngine;

// 挂在照小兔模型根节点，独立驱动发辫和裙摆，只读取本模型内的动画姿势。
[DefaultExecutionOrder(200), DisallowMultipleComponent]
public sealed class ZhaoSecondaryMotion : MonoBehaviour
{
    [SerializeField] private Spring braids = new Spring(2.1f, 0.50f, 0.35f, 27f, 3.2f);
    [SerializeField, Range(0f, 1f), Tooltip("发辫静止垂度。0 保留建模方向，1 让发尾完全垂下。")]
    private float braidDrape = 0.58f;
    [SerializeField] private Spring skirt = new Spring(3.4f, 0.65f, 0.22f, 15f, 1.8f);
    [SerializeField, Range(0, 8)] private float hemDegrees = 4f;

    // 控制弹簧响应、运动滞后、摆动范围和重力。
    [System.Serializable]
    private struct Spring
    {
        [Range(1, 8)] public float frequencyHz;
        [Range(0.2f, 1.5f)] public float dampingRatio;
        [Range(0, 1)] public float inertia;
        [Range(0, 45)] public float maxDegrees;
        [Range(0, 9.81f)] public float gravity;

        // 设置一组附属骨骼的默认响应。
        public Spring(float frequency, float damping, float lag, float angle, float down)
        {
            frequencyHz = frequency;
            dampingRatio = damping;
            inertia = lag;
            maxDegrees = angle;
            gravity = down;
        }
    }

    // 同一组骨链共享每帧的积分参数，避免为每条裙摆骨链重复计算。
    private readonly struct SpringStep
    {
        public readonly int count;
        public readonly float seconds, omega, stiffness, decay, angle, inertia, gravity;

        // 将配置换算为当前帧的子步长、阻尼和弧度上限。
        public SpringStep(Spring spring, float dt)
        {
            count = Mathf.CeilToInt(dt * 120f);
            seconds = dt / count;
            omega = 2f * Mathf.PI * spring.frequencyHz;
            stiffness = omega * omega;
            decay = Mathf.Exp(-2f * spring.dampingRatio * omega * seconds);
            angle = spring.maxDegrees * Mathf.Deg2Rad;
            inertia = spring.inertia;
            gravity = spring.gravity;
        }
    }

    private readonly Strand[] hair = new Strand[2];
    private readonly Strand[] panels = new Strand[15];
    private readonly Strand[] hems = new Strand[2];
    private SkinnedMeshRenderer cloth;
    private Transform[] originalBones, movingBones;
    private Transform pelvis, chest, leftThigh, rightThigh, leftKnee, rightKnee;
    private Transform tailBase, tailEnd;
    private bool reset;
    private Vector3 lastPosition;
    private Quaternion lastRotation;

    // 从模型自身的子树绑定骨骼与渲染器，保存初始蒙皮。
    private void Awake()
    {
        var bones = new Dictionary<string, Transform>();
        foreach (var bone in GetComponentsInChildren<Transform>(true))
            bones[bone.name] = bone;

        if (!bones.TryGetValue("pelvis", out pelvis) || !bones.TryGetValue("spine_05", out chest) ||
            !bones.TryGetValue("Skn_Tail_02", out tailBase) || !bones.TryGetValue("Skn_Tail_03", out tailEnd) ||
            !bones.TryGetValue("thigh_l", out leftThigh) || !bones.TryGetValue("thigh_r", out rightThigh) ||
            !bones.TryGetValue("calf_l", out leftKnee) || !bones.TryGetValue("calf_r", out rightKnee) ||
            !bones.TryGetValue("裙摆与饰结", out var mesh) || !mesh.TryGetComponent(out cloth))
        {
            Fail("躯干、兔尾、双腿或裙摆与饰结");
            return;
        }

        for (int j = 0; j < hair.Length; j++)
        {
            string prefix = j == 0 ? "左f_" : "右f_";
            var chain = new Transform[11];
            for (int i = 0; i < chain.Length; i++)
                if (!Resolve(bones, chain, i, prefix + (i + 1))) return;
            hair[j] = new Strand(chain, j == 0 ? -1 : 1);
        }

        // 腰头两节固定，第三节起响应惯性。每条纵向骨链使用相同的回弹参数。
        for (int j = 0; j < panels.Length; j++)
        {
            var chain = new Transform[6];
            for (int i = 0; i < chain.Length; i++)
                if (!Resolve(bones, chain, i, $"q_{i + 2}_{j}")) return;
            panels[j] = new Strand(chain);
        }

        originalBones = cloth.bones;
        int left = System.Array.IndexOf(originalBones, leftThigh);
        int right = System.Array.IndexOf(originalBones, rightThigh);
        if (left < 0 || right < 0)
        {
            Fail("裙边大腿蒙皮");
            return;
        }
        movingBones = (Transform[])originalBones.Clone();
        hems[0] = CreateHem(left, leftKnee);
        hems[1] = CreateHem(right, rightKnee);
    }

    // 确认链上每个节点都存在且父子顺序连续。
    private bool Resolve(Dictionary<string, Transform> bones, Transform[] chain, int i, string key)
    {
        if (bones.TryGetValue(key, out chain[i]) && (i == 0 || chain[i].parent == chain[i - 1])) return true;
        Fail(key);
        return false;
    }

    // 绑定不完整时只停用当前模型的附属运动。
    private void Fail(string part)
    {
        Debug.LogError($"照小兔动态骨骼绑定失败，检查 {part}。", this);
        enabled = false;
    }

    // 下摆主要由大腿蒙皮。仅替换裙子渲染器中的两处引用，代理先继承抬腿，再附加小角度摆动。
    private Strand CreateHem(int index, Transform knee)
    {
        Transform thigh = originalBones[index];
        Transform proxy = new GameObject("Hem_" + thigh.name).transform;
        proxy.SetParent(thigh, false);
        movingBones[index] = proxy;
        return new Strand(new[] { proxy, knee });
    }

    // 启用辅助蒙皮并在首帧重建平衡姿势。
    private void OnEnable()
    {
        if (movingBones == null) return;
        cloth.bones = movingBones;
        reset = true;
    }

    // 恢复模型原有蒙皮和附属骨骼的局部旋转。
    private void OnDisable()
    {
        if (movingBones == null) return;
        if (cloth) cloth.bones = originalBones;
        foreach (var strand in hair) strand.Restore();
        foreach (var strand in panels) strand.Restore();
        foreach (var strand in hems) strand.Restore();
    }

    // 移除本组件创建的裙摆辅助节点。
    private void OnDestroy()
    {
        foreach (var strand in hems)
            if (strand != null && strand.Root) Destroy(strand.Root.gameObject);
    }

    // 在动画求值后读取本帧姿势，分别推进发辫、裙片和下摆。
    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (movingBones == null || dt <= 0f) return;
        var position = transform.position;
        var rotation = transform.rotation;
        // 首帧、瞬移、长时间卡顿后重新贴合当前姿势，避免积累跨帧冲量。
        reset |= dt > 0.1f || (position - lastPosition).sqrMagnitude > 1f ||
                 Quaternion.Angle(rotation, lastRotation) > 90f;
        lastPosition = position;
        lastRotation = rotation;
        var torso = new Capsule(pelvis.position, chest.position, 0.20f);
        // 兔尾和发辫的半径合计 0.29 米，另留 4 毫米间距。
        var tail = new Capsule(tailBase.position, tailEnd.position, 0.29f + 0.004f);
        var left = new Capsule(leftThigh.position, leftKnee.position, 0.128f);
        var right = new Capsule(rightThigh.position, rightKnee.position, 0.128f);

        var hairStep = new SpringStep(braids, dt);
        var panelStep = new SpringStep(skirt, dt);
        var hem = skirt;
        hem.maxDegrees = Mathf.Min(hemDegrees, skirt.maxDegrees);
        hem.gravity = 0f;
        var hemStep = new SpringStep(hem, dt);

        Vector3 rightAxis = transform.right;
        foreach (var strand in hair) strand.Tick(hairStep, reset, torso, tail, braidDrape, rightAxis);
        foreach (var strand in panels) strand.Tick(panelStep, reset, left, right);
        foreach (var strand in hems) strand.Tick(hemStep, reset, default, default);
        reset = false;
    }

    // 只参与附属骨骼的近身避让，不向场景添加物理碰撞体。
    private readonly struct Capsule
    {
        private readonly Vector3 start, axis;
        private readonly float inverseLengthSquared, radius;

        public Capsule(Vector3 a, Vector3 b, float size)
        {
            start = a;
            axis = b - a;
            inverseLengthSquared = 1f / Mathf.Max(0.000001f, axis.sqrMagnitude);
            radius = size;
        }

        // 计算点在胶囊轴线段上的投影。
        private Vector3 ClosestPoint(Vector3 point)
        {
            float t = Mathf.Clamp01(Vector3.Dot(point - start, axis) * inverseLengthSquared);
            return start + t * axis;
        }

        // 检查辫节是否进入兔尾的避让范围。
        public bool Contains(Vector3 point) => (point - ClosestPoint(point)).sqrMagnitude < radius * radius;

        // 沿碰撞法线把内部点移回表面。
        public void PushOut(ref Vector3 point)
        {
            if (radius == 0f) return;
            Vector3 center = ClosestPoint(point);
            Vector3 offset = point - center;
            if (offset.sqrMagnitude < radius * radius)
                point = center + offset.normalized * radius;
        }
    }

    // 保存一条骨链的初始姿势、动态状态和最终输出。
    private sealed class Strand
    {
        private readonly Transform anchor;
        private readonly Transform[] bones;
        private readonly Quaternion[] restRotation, localRotation;
        private readonly Vector3[] rest, previous, target, points, velocity;
        private readonly Vector3[] lag;
        private readonly int braidSide;
        private bool Hanging => braidSide != 0;
        public Transform Root => bones[0];

        // 以首节的父节点为基准缓存初始骨段。
        public Strand(Transform[] chain, int braidSide = 0)
        {
            this.braidSide = braidSide;
            bones = chain;
            anchor = Root.parent;
            int n = bones.Length;
            rest = new Vector3[n];
            previous = new Vector3[n];
            target = new Vector3[n];
            points = new Vector3[n];
            velocity = new Vector3[n];
            if (Hanging) lag = new Vector3[n];
            restRotation = new Quaternion[n - 1];
            localRotation = new Quaternion[n - 1];
            Quaternion inverse = Quaternion.Inverse(anchor.rotation);
            for (int i = 0; i < n; i++)
            {
                rest[i] = anchor.InverseTransformPoint(bones[i].position);
                if (i == n - 1) break;
                restRotation[i] = inverse * bones[i].rotation;
                localRotation[i] = bones[i].localRotation;
            }
        }

        // 只还原本链实际写入过的骨骼。
        public void Restore()
        {
            for (int i = 0; i < localRotation.Length; i++)
                if (bones[i]) bones[i].localRotation = localRotation[i];
        }

        // 先求目标姿势和动态响应，再把修正后的方向转换为骨骼旋转。
        public void Tick(in SpringStep step, bool restart, Capsule first, Capsule second,
            float drape = 0f, Vector3 rightAxis = default)
        {
            Matrix4x4 matrix = anchor.localToWorldMatrix;
            if (Hanging)
                CalculateHangingPose(matrix, step.omega, step.gravity, drape, first);
            else
                for (int i = 0; i < bones.Length; i++)
                    target[i] = matrix.MultiplyPoint3x4(rest[i]);

            if (restart)
            {
                System.Array.Copy(target, points, target.Length);
                System.Array.Clear(velocity, 0, velocity.Length);
                if (Hanging) System.Array.Clear(lag, 0, lag.Length);
            }
            else if (Hanging)
                SimulateBraid(step);
            else
                SimulateSkirt(step, first, second);

            if (Hanging) ClearTail(second, rightAxis * braidSide);

            // 发辫的平衡姿势已经弯曲，写回时仍要从原始骨段求转角，否则会抵消静态垂度。
            Quaternion rotation = anchor.rotation;
            for (int i = 0; i < bones.Length - 1; i++)
            {
                Vector3 bind = Hanging ? matrix.MultiplyVector(rest[i + 1] - rest[i]) : target[i + 1] - target[i];
                Quaternion bend = Quaternion.FromToRotation(bind, points[i + 1] - points[i]);
                bones[i].rotation = bend * rotation * restRotation[i];
            }
            System.Array.Copy(target, previous, target.Length);
        }

        // 在建模方向和自然下垂方向之间调节静止弧度，保持每节长度和动态回弹参数不变。
        private void CalculateHangingPose(Matrix4x4 matrix, float omega, float gravity, float drape,
            Capsule torso)
        {
            target[0] = matrix.MultiplyPoint3x4(rest[0]);
            for (int i = 1; i < bones.Length; i++)
            {
                Vector3 bind = matrix.MultiplyVector(rest[i] - rest[i - 1]);
                float stiffness = omega * (bones.Length - 1 - i) / (bones.Length - 2);
                Vector3 pull = bind * (stiffness * stiffness) + Vector3.down * gravity;
                Vector3 parent = target[i - 1];
                float length = bind.magnitude;
                Vector3 next = parent + (pull.sqrMagnitude > 1e-6f
                    ? Vector3.Slerp(bind, pull.normalized * length, drape)
                    : bind);
                torso.PushOut(ref next);
                target[i] = parent + (next - parent).normalized * length;
            }
        }

        // 兔尾上方的碰撞法线朝上。将避让分布到整段辫子，避免单独顶起接触点。
        private void ClearTail(Capsule tail, Vector3 outward)
        {
            for (int i = 1; i < points.Length; i++)
            {
                if (!tail.Contains(points[i])) continue;

                // 只在接近兔尾时寻找足够的侧移量。稍向下倾斜，保留原本的下落趋势。
                Vector3 steer = outward + Vector3.down * 0.28f;
                float low = 0f, high = 1.15f;
                for (int pass = 0; pass < 10; pass++)
                {
                    float mid = (low + high) * 0.5f;
                    if (RouteBraid(steer * mid, tail, false)) high = mid;
                    else low = mid;
                }
                RouteBraid(steer * high, tail, true);
                return;
            }
        }

        // 试算侧移后的整条辫子，只有最终选定的路线才写入输出。
        private bool RouteBraid(Vector3 steer, Capsule tail, bool apply)
        {
            Vector3 source = points[0], routed = source;
            for (int i = 1; i < points.Length; i++)
            {
                Vector3 segment = points[i] - source;
                source = points[i];
                // 上段共同绕行，从第四节起渐弱，发绳和发尾保持原来的方向。
                float weight = Mathf.SmoothStep(1f, 0f, (i - 3) / 5f);
                routed += (segment.normalized + steer * weight).normalized * segment.magnitude;
                if (apply) points[i] = routed;
                else if (tail.Contains(routed)) return false;
            }
            return true;
        }

        // 发辫只积累相对平衡姿势的弹簧位移。限长、限角和避让只作用于输出，避免把修正量变成下一帧的冲量。
        private void SimulateBraid(in SpringStep spring)
        {
            points[0] = target[0];
            for (int i = 1; i < points.Length; i++)
            {
                float fraction = (float)i / (points.Length - 1);
                float inertia = spring.inertia * fraction * fraction;
                Vector3 travel = (target[i] - previous[i]) * (inertia / spring.count);
                for (int step = 0; step < spring.count; step++)
                {
                    lag[i] -= travel;
                    velocity[i] = velocity[i] * spring.decay - lag[i] * (spring.stiffness * spring.seconds);
                    lag[i] += velocity[i] * spring.seconds;
                }

                Vector3 segment = target[i] - target[i - 1];
                Vector3 axis = segment.normalized;
                Vector3 offset = lag[i] - lag[i - 1];
                Vector3 tangent = offset - axis * Vector3.Dot(axis, offset);
                Vector3 direction = Vector3.RotateTowards(axis, (segment + tangent).normalized, spring.angle, 0f);
                if (i > 1)
                {
                    Vector3 prior = points[i - 1] - points[i - 2];
                    direction = Vector3.RotateTowards(prior.normalized, direction, 15f * Mathf.Deg2Rad, 0f);
                }
                points[i] = points[i - 1] + direction * segment.magnitude;
            }
        }

        // 裙片与裙边继续沿用各自骨段的贴身约束。
        private void SimulateSkirt(in SpringStep spring, Capsule first, Capsule second)
        {
            Vector3 gravity = Vector3.down * spring.gravity;
            for (int step = 1; step <= spring.count; step++)
            {
                float t = (float)step / spring.count;
                Vector3 parentGoal = Vector3.LerpUnclamped(previous[0], target[0], t);
                points[0] = parentGoal;
                for (int i = 1; i < bones.Length; i++)
                {
                    Vector3 goal = Vector3.LerpUnclamped(previous[i], target[i], t);
                    Vector3 follow = (target[i] - previous[i]) * ((1f - spring.inertia) / spring.count);
                    Vector3 origin = points[i] + follow;
                    Vector3 acceleration = (goal - origin) * spring.stiffness + gravity;
                    Vector3 next = origin + (velocity[i] * spring.decay + acceleration * spring.seconds) * spring.seconds;
                    first.PushOut(ref next);
                    second.PushOut(ref next);

                    Vector3 segment = goal - parentGoal;
                    Vector3 direction = next - points[i - 1];
                    Vector3 limited = Vector3.RotateTowards(segment.normalized, direction.normalized, spring.angle, 0f);
                    points[i] = points[i - 1] + limited * segment.magnitude;
                    velocity[i] = (points[i] - origin) / spring.seconds;
                    parentGoal = goal;
                }
            }
        }
    }
}
