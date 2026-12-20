using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Animations.Rigging;

// 在主线程地面探测与动画作业之间交换一只脚的几何、接触权重及采样有效期。
public struct GroundFootFrame
{
    public SolePoints sole; // 上次求值、尚未经过 IK 的世界坐标鞋底。
    public Vector3 queriedAnchor, normal;
    internal Vector3 velocity;
    internal Vector3 groundPoint, groundNormal; // 当前胶囊支撑面，仅在单脚样本不足时托起鞋底。
    internal readonly bool Grounded => groundNormal.y > 0f;
    private bool hasPose;
    public Vector3 plantOffset; // 未混合的水平偏移，避免半承重时逐帧重复衰减。
    public float plantLimit, baseY, maxHeight, clearance;
    internal Vector3 correction; // 本帧实际施加的水平和竖直修正。
    public float surfaceWeight, contact, maxDrift, maxDrop;
    public int generation, surfaceId;
    public bool captured;

    // 只检查主点的水平漂移，允许脚尖绕它滚动。
    internal readonly bool InRange(Vector3 anchor)
    {
        Vector3 drift = anchor - queriedAnchor;
        drift.y = 0f;
        return drift.sqrMagnitude <= maxDrift * maxDrift;
    }

    internal void Capture(SolePoints current, float support, float dt)
    {
        velocity = hasPose && dt > 1e-5f ? (current.anchor - sole.anchor) / dt : Vector3.zero;
        hasPose = true;

        // 落脚初期少累积摆动速度，完全承重后保留世界接触点，离地时随支撑曲线释放。
        if (surfaceWeight > 0f && plantLimit > 0f && contact > 0f && support > 0f)
        {
            Vector3 shift = plantOffset + (sole.anchor - current.anchor) * (contact * contact);
            shift.y = 0f;
            plantOffset = Vector3.ClampMagnitude(shift, plantLimit);
        }
        else
            plantOffset = Vector3.zero;

        // 主线程探测的是修正后的接触点。用同一个点检查漂移，避免转身时反复丢失支撑面。
        correction = plantOffset * (support * surfaceWeight);
        if (!InRange(current.anchor + correction))
        {
            surfaceWeight = 0f;
            surfaceId = 0;
            plantOffset = correction = Vector3.zero;
        }
        sole = current;
        contact = support;
        captured = true;
        if (Grounded) correction.y = HeightOffset(current);
    }

    private readonly float HeightOffset(in SolePoints current)
    {
        // 落地、蹬地时鞋跟和前掌轮流承重。只消除最低点的穿地，不压平抬起的脚跟。
        float lowest = Mathf.Min(current.heel.y, Mathf.Min(Mathf.Min(current.anchor.y, current.forefoot.y),
            Mathf.Min(current.outside.y, current.toe.y))) - baseY;
        // 胶囊的支撑面只用来托起脚，不用于下压、锁脚或旋转。
        float floorLift = 0f;
        if (surfaceWeight < 1f)
        {
            float depth = groundNormal.y >= FootGroundProbe.FlatNormalY
                ? -lowest : Penetration(current, groundPoint, groundNormal);
            floorLift = Mathf.Clamp(depth + clearance, 0f, maxHeight);
        }
        if (surfaceWeight <= 0f) return floorLift;

        float height = SurfaceY(current.anchor + correction) + clearance - baseY;
        float lift = 0f;
        if (contact < 1f)
        {
            // 上坡时脚尖前方的地面可能比踝下更高，摆动脚也要留出这段空间。
            lift = Mathf.Clamp(Penetration(current, queriedAnchor, normal) + clearance, 0f, maxHeight);
        }
        float planted = Mathf.Clamp(height + Mathf.Max(-lowest, -0.012f), -maxHeight, maxHeight);
        return Mathf.Lerp(floorLift, Mathf.Lerp(lift, planted, contact), surfaceWeight);
    }

    // 沿法线取最深点，再换算成竖直抬脚距离。
    private static float Penetration(in SolePoints foot, Vector3 point, Vector3 normal)
    {
        float Depth(Vector3 p) => Vector3.Dot(normal, point - p);
        float depth = Mathf.Max(Mathf.Max(Depth(foot.anchor), Depth(foot.forefoot)),
            Mathf.Max(Depth(foot.toe), Depth(foot.outside)));
        return Mathf.Max(depth, Depth(foot.heel)) / normal.y;
    }

    // 仅对通过坡度检查的支撑面求值，法线竖直分量为正。
    internal readonly float SurfaceY(Vector3 point)
    {
        Vector3 delta = point - queriedAnchor;
        return queriedAnchor.y - (normal.x * delta.x + normal.z * delta.z) / normal.y;
    }

    // 忽略浮点舍入误差，平地且没有水平滑移时直接输出基础动画。
    internal readonly bool NeedsCorrection => correction.sqrMagnitude > 1e-8f ||
        (surfaceWeight > 0f && contact > 0f && normal != Vector3.up);
}

// 保存本角色骨盆已经施加的下降量和双向调整速度，供采样器与动画作业共享。
public struct GroundPelvisState
{
    public float appliedDrop; // 相对本帧基础动画的下降量，单位为米。
    public float uphillDrop; // 由当前坡面和根节点的实际爬升量给出的下降目标下限。
    public float maxAdjustSpeed; // 米/秒。
    public float response;

    // 接近目标时平滑减速。向下跟随支撑脚更快，回正时缓和两脚交接引起的上下起伏。
    internal void Adjust(float target, float dt)
    {
        float time = target > appliedDrop ? response * 0.5f : response;
        float blend = time > 0f ? 1f - Mathf.Exp(-dt / time) : 1f;
        float next = Mathf.Lerp(appliedDrop, target, blend);
        appliedDrop = Mathf.MoveTowards(appliedDrop, next, maxAdjustSpeed * dt);
        if (target == 0f && appliedDrop < 0.0001f) appliedDrop = 0f;
    }
}

// 使用同一帧的基础姿势生成双足目标，并在细节 IK 之前一次调整骨盆。
[Unity.Burst.BurstCompile]
public struct FootGroundingJob : IWeightedAnimationJob
{
    public ReadWriteTransformHandle pelvis;
    public GroundLegJob left, right;
    public FloatProperty leftSupport, rightSupport;
    public NativeArray<GroundFootFrame> frames;
    public NativeArray<GroundPelvisState> pelvisState;
    public FloatProperty jobWeight { get; set; }

    // 角色根运动继续由刚体管理。
    public void ProcessRootMotion(AnimationStream stream) { }

    // 在基础姿势上确定两脚目标，按速度上限施加本帧骨盆补偿。
    public void ProcessAnimation(AnimationStream stream)
    {
        float influence = jobWeight.Get(stream);
        var state = pelvisState[0];
        if (influence <= 0f)
        {
            left.Release(stream);
            right.Release(stream);
            state.appliedDrop = 0f;
            pelvisState[0] = state;
            // 主线程已在采样后清除 captured，本次未求值时不发布下一帧的脚位。
            return;
        }

        var l = frames[0];
        var r = frames[1];
        Pose leftPose = left.Capture(stream, ref l, leftSupport.Get(stream));
        Pose rightPose = right.Capture(stream, ref r, rightSupport.Get(stream));
        frames[0] = l;
        frames[1] = r;

        // 即使已回到平地，也要在骨盆回正前保留两只有效脚的目标。
        float weight = l.NeedsCorrection || r.NeedsCorrection || state.appliedDrop > 0f || state.uphillDrop > 0f
            ? influence : 0f;
        var lt = left.Prepare(stream, l, leftPose, weight);
        var rt = right.Prepare(stream, r, rightPose, weight);
        float drop = Mathf.Max(Mathf.Max(lt.drop, rt.drop), state.uphillDrop * weight);
        state.Adjust(drop, Mathf.Abs(stream.deltaTime));
        if (state.appliedDrop > 0f)
            pelvis.SetPosition(stream, pelvis.GetPosition(stream) + Vector3.down * state.appliedDrop);
        left.Commit(stream, lt, state.appliedDrop);
        right.Commit(stream, rt, state.appliedDrop);
        pelvisState[0] = state;
    }
}

// 腿部在骨盆受击偏移之后求解。同一个双骨骼约束分别控制踝部位置和接触时的贴坡旋转。
public struct GroundLegJob
{
    private ReadOnlyTransformHandle thigh, calf, ankle;
    private ReadWriteTransformHandle goal;
    private FloatProperty legWeight, rotationWeight;
    private SolePoints sole;

    // 绑定单侧骨链，并将该侧鞋底标定点换算为模型实际尺度。
    public static GroundLegJob Bind(Animator animator, GroundFootBinding binding)
    {
        ref var leg = ref binding.leg.data;
        var points = binding.sole.TransformBy(Matrix4x4.Scale(leg.tip.lossyScale));
        return new GroundLegJob
        {
            thigh = ReadOnlyTransformHandle.Bind(animator, leg.root),
            calf = ReadOnlyTransformHandle.Bind(animator, leg.mid),
            ankle = ReadOnlyTransformHandle.Bind(animator, leg.tip),
            goal = ReadWriteTransformHandle.Bind(animator, leg.target),
            legWeight = FloatProperty.BindCustom(animator,
                ConstraintsUtils.ConstructCustomPropertyName(binding.leg, "m_Weight")),
            rotationWeight = FloatProperty.Bind(animator, binding.leg,
                ((ITwoBoneIKConstraintData)leg).targetRotationWeightFloatProperty),
            sole = points
        };
    }

    internal void Release(AnimationStream stream) => legWeight.Set(stream, 0f);

    internal Pose Capture(AnimationStream stream, ref GroundFootFrame frame, float support)
    {
        ankle.GetGlobalTR(stream, out Vector3 position, out Quaternion rotation);
        frame.Capture(sole.TransformBy(Matrix4x4.TRS(position, rotation, Vector3.one)),
            Mathf.Clamp01(support), Mathf.Abs(stream.deltaTime));
        return new Pose(position, rotation);
    }

    internal struct Target
    {
        internal Vector3 position, hip, ankle;
        internal Quaternion rotation;
        internal float weight, drop;
        internal LegBend bend;
    }

    internal Target Prepare(AnimationStream stream, in GroundFootFrame frame, Pose pose, float influence)
    {
        // 即使摆动脚没有可靠地面，也要抵消另一侧带来的骨盆下降。
        float positionWeight = influence * legWeight.Get(stream);
        legWeight.Set(stream, positionWeight);
        if (positionWeight <= 0f)
            return default;

        // TwoBoneIK 会将旋转权重乘以总权重，这里只写接触曲线。
        float contact = frame.contact * frame.surfaceWeight;
        rotationWeight.Set(stream, contact);
        Quaternion rotation = contact > 0f ? Quaternion.FromToRotation(Vector3.up, frame.normal) * pose.rotation : pose.rotation;
        Vector3 pivotOffset = pose.rotation * sole.anchor - rotation * sole.anchor;
        Vector3 hip = thigh.GetPosition(stream);
        Vector3 knee = calf.GetPosition(stream);
        var target = new Target
        {
            hip = hip, ankle = pose.position, weight = positionWeight, rotation = rotation,
            position = pose.position + frame.correction + pivotOffset * contact,
            bend = new LegBend(knee - hip, pose.position - knee, thigh.GetLocalScale(stream), thigh.GetRotation(stream))
        };
        if (contact <= 0f) return target;
        float reach = target.bend.Reach;
        Vector3 delta = hip - Vector3.Lerp(pose.position, target.position, positionWeight);
        float horizontalSquared = delta.x * delta.x + delta.z * delta.z;
        float verticalReach = Mathf.Sqrt(Mathf.Max(0f, reach * reach - horizontalSquared));
        target.drop = Mathf.Clamp(delta.y - verticalReach, 0f, frame.maxDrop);
        return target;
    }

    // 骨盆的实际位移受速度限制。等两腿共用的下降量确定后，再换算给双骨骼求解器的目标。
    internal void Commit(AnimationStream stream, in Target target, float drop)
    {
        if (target.weight <= 0f) return;
        Vector3 displacement = Vector3.down * drop;
        Vector3 offset = Vector3.Lerp(target.ankle + displacement, target.position, target.weight)
            - (target.hip + displacement);
        Vector3 correction = target.bend.Correction(offset);
        goal.SetGlobalTR(stream, target.position + correction / target.weight, target.rotation);
    }
}

// 动画对大腿做横向缩放时，膝盖弯曲也会改变小腿的世界长度。
// 在腿的弯曲平面内求真实角度，再把同一角度换算成 TwoBoneIK 采用的定长三角形。
internal readonly struct LegBend
{
    internal readonly float Reach;
    private readonly float thigh, calfSquared, along, across, lateralScale, straightSquared;

    internal LegBend(Vector3 upper, Vector3 lower, Vector3 scale, Quaternion rotation) : this()
    {
        thigh = upper.magnitude;
        calfSquared = lower.sqrMagnitude;
        Reach = thigh + Mathf.Sqrt(calfSquared);
        if (thigh < 1e-5f || calfSquared < 1e-8f || scale.x <= 0f || scale.y <= 0f || scale.z <= 0f ||
            (Mathf.Abs(scale.x - scale.y) + Mathf.Abs(scale.x - scale.z) < 1e-4f)) return;

        Vector3 axis = upper / thigh;
        along = Vector3.Dot(axis, lower);
        Vector3 side = lower - along * axis;
        across = side.magnitude;
        if (across < 1e-5f) return;
        var inverse = Quaternion.Inverse(rotation);
        var reciprocal = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
        float axial = Vector3.Scale(inverse * axis, reciprocal).magnitude;
        float lateral = Vector3.Scale(inverse * (side / across), reciprocal).magnitude;
        lateralScale = axial / lateral;
        float natural = across / lateralScale;
        straightSquared = along * along + natural * natural;
        Reach = thigh + Mathf.Sqrt(straightSquared);
    }

    internal Vector3 Correction(Vector3 offset)
    {
        float distanceSquared = offset.sqrMagnitude;
        if (straightSquared <= 0f || distanceSquared < 1e-8f) return Vector3.zero;
        // d² = (大腿长 + x)² + 横向缩放² × (小腿原长² - x²)，x 为目标小腿沿大腿的投影。
        float k2 = lateralScale * lateralScale;
        float f = Mathf.Min(distanceSquared, Reach * Reach) - thigh * thigh - k2 * straightSquared;
        float x = f / (thigh + Mathf.Sqrt(Mathf.Max(0f, thigh * thigh + (1f - k2) * f)));
        float y = Mathf.Sqrt(Mathf.Max(0f, straightSquared - x * x));
        float natural = across / lateralScale;
        float cos = (along * x + natural * y) / straightSquared;
        float sin = (along * y - natural * x) / straightSquared;
        float projected = along * cos - across * sin;
        float solveSquared = thigh * thigh + calfSquared + 2f * thigh * projected;
        return offset * (Mathf.Sqrt(Mathf.Max(0f, solveSquared) / distanceSquared) - 1f);
    }
}
