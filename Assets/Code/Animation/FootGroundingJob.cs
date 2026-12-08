using Unity.Collections;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Animations.Rigging;

// 在主线程地面探测与动画作业之间交换一只脚的几何、接触权重及采样有效期。
public struct GroundFootFrame
{
    public SolePoints localSample, queriedWorld;
    public Matrix4x4 worldToCharacter;
    public Vector3 normal;
    public float heightOffset; // A 点命中高度相对胶囊底部的有符号偏差，单位为米。
    public float surfaceWeight, contact, maxDrift, maxDrop;
    public int generation;
    public bool captured;

    // 忽略射线浮点舍入造成的微小误差，平地零偏差时直接输出基础动画。
    public bool NeedsCorrection => surfaceWeight > 0f &&
        (Mathf.Abs(heightOffset) > 0.00001f || (contact > 0f && normal != Vector3.up));
}

// 保存本角色骨盆已经施加的下降量和双向调整速度，供采样器与动画作业共享。
public struct GroundPelvisState
{
    public float appliedDrop; // 相对本帧基础动画的下降量，单位为米。
    public float maxAdjustSpeed; // 米/秒。
}

// 使用同一帧的基础姿势生成双足目标，并在细节 IK 之前一次调整骨盆。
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
        var l = frames[0];
        var r = frames[1];
        l.contact = Mathf.Clamp01(leftSupport.Get(stream));
        r.contact = Mathf.Clamp01(rightSupport.Get(stream));
        l.captured = r.captured = influence > 0f;
        var state = pelvisState[0];
        bool needsCorrection = l.NeedsCorrection || r.NeedsCorrection;
        // 即使已回到平地，也要在骨盆回正前保留两只有效脚的目标。
        float weight = needsCorrection || state.appliedDrop > 0f ? influence : 0f;
        float leftDrop = left.Prepare(stream, ref l, weight);
        float rightDrop = right.Prepare(stream, ref r, weight);
        float targetDrop = needsCorrection ? Mathf.Max(leftDrop, rightDrop) : 0f;
        state.appliedDrop = influence > 0f ? Mathf.MoveTowards(state.appliedDrop, targetDrop,
            state.maxAdjustSpeed * Mathf.Abs(stream.deltaTime)) : 0f;
        if (state.appliedDrop > 0f)
            pelvis.SetPosition(stream, pelvis.GetPosition(stream) + Vector3.down * state.appliedDrop);
        pelvisState[0] = state;
        frames[0] = l;
        frames[1] = r;
    }
}

// 将一侧鞋底贴合支撑面，交给既有双骨骼 IK 定位、脚掌约束定向。
public struct GroundLegJob
{
    private ReadOnlyTransformHandle thigh, calf, ankle;
    private ReadWriteTransformHandle goal;
    private FloatProperty legWeight, footWeight;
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
            legWeight = BindWeight(animator, binding.leg), footWeight = BindWeight(animator, binding.foot),
            sole = points
        };
    }

    // 绑定包内已计算过 Rig 层权重的同名动画流属性。
    private static FloatProperty BindWeight(Animator animator, Component constraint) =>
        FloatProperty.BindCustom(animator, ConstraintsUtils.ConstructCustomPropertyName(constraint, "m_Weight"));

    // 捕获 IK 前鞋底位置，校验上一帧探测范围，输出同一目标所需的踝部姿势和骨盆下降量。
    public float Prepare(AnimationStream stream, ref GroundFootFrame frame, float influence)
    {
        ankle.GetGlobalTR(stream, out Vector3 anklePosition, out Quaternion ankleRotation);
        var current = sole.TransformBy(Matrix4x4.TRS(anklePosition, ankleRotation, Vector3.one));
        frame.localSample = current.TransformBy(frame.worldToCharacter);
        float weight = influence * frame.surfaceWeight;
        if (weight > 0f && Drifted(current, frame.queriedWorld, frame.maxDrift))
        {
            weight = 0f;
            frame.surfaceWeight = 0f;
        }
        float positionWeight = weight * legWeight.Get(stream);
        legWeight.Set(stream, positionWeight);
        footWeight.Set(stream, weight * frame.contact * footWeight.Get(stream));
        if (weight <= 0f)
            return 0f;

        // 两个目标都有同一竖直高差，接触权重只混合绕鞋底主点贴坡产生的偏移。
        Quaternion rotation = Quaternion.FromToRotation(Vector3.up, frame.normal) * ankleRotation;
        Vector3 heightOffset = Vector3.up * frame.heightOffset;
        Vector3 supportTarget = current.anchor + heightOffset - rotation * sole.anchor;
        goal.SetGlobalTR(stream, Vector3.Lerp(anklePosition + heightOffset, supportTarget, frame.contact), rotation);
        if (frame.contact <= 0f)
            return 0f;

        Vector3 hip = thigh.GetPosition(stream);
        Vector3 knee = calf.GetPosition(stream);
        float reach = Vector3.Distance(hip, knee) + Vector3.Distance(knee, anklePosition);
        // 骨盆仍按原有的支撑目标和接触权重计算下降量。
        Vector3 delta = hip - Vector3.Lerp(anklePosition, supportTarget, positionWeight * frame.contact);
        float horizontalSquared = delta.x * delta.x + delta.z * delta.z;
        float verticalReach = Mathf.Sqrt(Mathf.Max(0f, reach * reach - horizontalSquared));
        return Mathf.Clamp(delta.y - verticalReach, 0f, frame.maxDrop);
    }

    // 在快速迈步或转身后淘汰已经离开原水平采样范围的平面。
    private static bool Drifted(SolePoints now, SolePoints previous, float limit)
    {
        float squared = limit * limit;
        return HorizontalSquared(now.anchor - previous.anchor) > squared ||
            HorizontalSquared(now.forefoot - previous.forefoot) > squared ||
            HorizontalSquared(now.toe - previous.toe) > squared ||
            HorizontalSquared(now.outside - previous.outside) > squared;
    }

    // 取世界水平面上的距离平方。
    private static float HorizontalSquared(Vector3 v) => v.x * v.x + v.z * v.z;
}
