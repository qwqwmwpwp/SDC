using System.Collections.Generic;
using UnityEngine;

// 由相邻物理状态生成只读表现快照，插值结果不参与刚体驱动。
public readonly struct MotionSnapshot
{
    internal const float RestSpeed = 0.05f; // 站稳与动画起步共用的速度边界，米/秒。
    public readonly Vector3 Forward;
    public readonly float SideSpeed;
    public readonly float ForwardSpeed;
    public readonly float TurnRate;
    public readonly float TravelTurnRate; // 世界水平速度方向的转速，度/秒。
    public readonly bool CanStand, BlockedAtRest;
    public readonly float SurfaceSpeed; // 沿支撑面表现速度，米/秒。

    // 以米每秒和度每秒记录动画所需的有符号运动量。
    public MotionSnapshot(float sideSpeed, float forwardSpeed, float turnRate, bool canStand = false,
        float surfaceSpeed = 0f, bool blockedAtRest = false, float travelTurnRate = 0f, Vector3 forward = default)
    {
        Forward = forward;
        SideSpeed = sideSpeed;
        ForwardSpeed = forwardSpeed;
        TurnRate = turnRate;
        TravelTurnRate = travelTurnRate;
        CanStand = canStand;
        SurfaceSpeed = surfaceSpeed;
        BlockedAtRest = blockedAtRest;
    }
}

// 固定步只向运动规则公开主动速度与支撑条件，外力和重力由物理侧处理。
internal readonly struct MotionStep
{
    internal readonly float Seconds;
    internal readonly Vector3 Forward, SupportChange, ActiveVelocity;
    internal readonly bool CanStand;
    private readonly Vector3 plane;

    // 将主动速度约束到当前运动平面。
    internal MotionStep(float seconds, Vector3 forward, Vector3 plane, Vector3 active,
        bool canStand, Vector3 supportChange)
    {
        Seconds = seconds;
        Forward = forward;
        this.plane = plane;
        ActiveVelocity = Vector3.ProjectOnPlane(active, plane);
        CanStand = canStand;
        SupportChange = supportChange;
    }

    // 输入方向与实际发力方向使用同一支撑面，无支撑时使用水平面。
    internal Vector3 SurfaceDirection(Vector3 target) => Vector3.ProjectOnPlane(target, plane).normalized;
}

// 描述本步主动速度记录、施加给刚体的速度增量与绕世界竖轴的转速。
internal readonly struct MotionChange
{
    internal readonly Vector3 Velocity, Delta;
    internal readonly float TurnRate; // 度/秒。

    // 增量相对规则实际采用的起点计算，避免覆盖刚体的其他速度分量。
    internal MotionChange(Vector3 previous, Vector3 velocity, float turnRate)
    {
        Velocity = velocity;
        Delta = velocity - previous;
        TurnRate = turnRate;
    }
}

// 负责刚体接触、承重与重力校正，统一应用固定步计算的运动变化。
public sealed class CharacterPhysics
{
    // 本地才存在的骨骼、布娃娃与临时表现都不能决定出生点、AI 视线和移动。
    internal static readonly int GameplayMask = Physics.DefaultRaycastLayers &
        ~LayerMask.GetMask("CharacterHurtbox", "CharacterRagdoll");
    private readonly Rigidbody body;
    private readonly RigidbodyInterpolation interpolation;
    private readonly bool useGravity;
    private double supportTime = double.NegativeInfinity;
    internal bool MotorReleased { get; private set; }
    internal Vector3 Position => body.transform.position;
    internal Vector3 FinalVelocity { get; private set; }
    internal bool WasSupported { get; private set; }
    internal CapsuleCollider Capsule => body.GetComponent<CapsuleCollider>();
    internal Vector3 MotorPosition => body.position;
    internal float MotorYaw => body.rotation.eulerAngles.y;
    internal Vector3 Velocity => body.velocity;

    // 按最近接触确定支撑。致死时单独保留该结果供本机选择死亡起势。
    internal bool Supported
    {
        get
        {
            // 副本刚交还物理时还没有碰撞回调，只沿用交接当步的支撑。
            if (supportTime == Time.fixedTimeAsDouble) return true;
            foreach (var contact in contacts)
                if (contact.otherCollider && contact.otherCollider.enabled &&
                    contact.otherCollider.gameObject.activeInHierarchy && contact.normal.y > 0.5f &&
                    contact.point.y < body.worldCenterOfMass.y && Vector3.Dot(body.velocity, contact.normal) < 0.5f)
                    return true;
            return false;
        }
    }

    private readonly List<ContactPoint> contacts = new List<ContactPoint>(8);
    private Vector3 movementVelocity; // 经过接触修正的主动速度，不包含额外冲量。
    private Vector3 gravityVelocity; // 尚未被支撑抵消的重力增量，用于着地交接。
    private Vector3 standingNormal; // 最近物理步确认可以站稳的支撑法线。
    private Vector3 preStepVelocity;
    private Quaternion preStepRotation;
    private float preStepYaw, stepSeconds;
    public Vector3 Forward => body.rotation * Vector3.forward;

    // 绑定竖直角色根节点上的刚体。
    public CharacterPhysics(Rigidbody body)
    {
        this.body = body;
        interpolation = body.interpolation;
        useGravity = body.useGravity;
    }

    // 副本直接使用网络插值后的位姿。还给本机时恢复预制体配置，避免再插值一遍。
    internal void SetReplica(bool replica, Vector3 position, float yaw, Vector3 velocity, float turnRate,
        bool supported)
    {
        if (MotorReleased) return;
        ResetMotion();
        body.interpolation = RigidbodyInterpolation.None;
        body.isKinematic = replica;
        body.useGravity = !replica && useGravity;
        Place(position, yaw);
        if (replica) return;
        body.velocity = velocity;
        SetYawRate(turnRate);
        movementVelocity = supported ? velocity : Vector3.ProjectOnPlane(velocity, Vector3.up);
        if (supported) supportTime = Time.fixedTimeAsDouble;
        body.interpolation = interpolation;
    }

    internal void Place(Vector3 position, float yaw)
    {
        if (MotorReleased) return;
        var rotation = Quaternion.Euler(0f, yaw, 0f);
        // 写刚体后，Transform 可能到下个固定步才刷新。副本在本帧就要按这个端点
        // 驱动模型和受击区，否则大幅跳变时会上报新序号和旧落点。
        if (body.isKinematic)
        {
            var root = body.transform;
            if (root.position != position || root.rotation != rotation)
                root.SetPositionAndRotation(position, rotation);
        }
        body.position = position;
        body.rotation = rotation;
    }

    // 受击方的末帧只修正位置，保留主机已经推进的制动、转向和重力。
    internal void CorrectPosition(Vector3 position)
    {
        if (MotorReleased) return;
        bool supported = Supported;
        body.position = position;
        contacts.Clear();
        supportTime = supported ? Time.fixedTimeAsDouble : double.NegativeInfinity;
    }

    // 生命确认时统一停止移动并撤销胶囊。保留末速度给本机死亡表现，无需等待动画结束。
    internal void ReleaseMotor()
    {
        if (MotorReleased) return;
        FinalVelocity = body.velocity;
        WasSupported = Supported;
        MotorReleased = true;
        ResetMotion();
        if (body.TryGetComponent<CapsuleCollider>(out var capsule)) capsule.enabled = false;
        body.interpolation = RigidbodyInterpolation.None;
        body.isKinematic = true;
        body.useGravity = false;
    }

    // 用本步的碰撞点替换同一外部碰撞体的旧接触。
    public void UpdateContacts(Collision collision)
    {
        RemoveContacts(collision.collider);
        for (int i = 0; i < collision.contactCount; i++)
            contacts.Add(collision.GetContact(i));
    }

    // 释放已经结束的碰撞对，不影响角色同时接触的其他表面。
    public void RemoveContacts(Collider other)
    {
        for (int i = contacts.Count - 1; i >= 0; i--)
        {
            if (contacts[i].otherCollider == other)
                contacts.RemoveAt(i);
        }
    }

    // 停用时释放接触和本次控制期间累积的速度记录。
    public void ResetMotion()
    {
        contacts.Clear();
        supportTime = double.NegativeInfinity;
        movementVelocity = Vector3.zero;
        gravityVelocity = Vector3.zero;
        standingNormal = Vector3.zero;
        stepSeconds = 0f;
    }

    // 先校正被碰撞挡住的速度，求出本步支撑条件与需要一并施加的重力补偿。
    internal MotionStep PrepareStep(float seconds, float groundSupport, float externalDeceleration)
    {
        preStepVelocity = body.velocity;
        preStepRotation = body.rotation;
        preStepYaw = body.angularVelocity.y;
        stepSeconds = seconds;
        Vector3 gravityStep = body.useGravity ? Physics.gravity * seconds : Vector3.zero;
        Vector3 support = ReadSupport(preStepVelocity + gravityStep);
        // 交接后第一次碰撞回调在本步求解之后。站立者先按水平面制动一次，避免白跑一整步。
        if (support == Vector3.zero && Time.fixedTimeAsDouble - supportTime <= seconds + 0.000001)
            support = Vector3.up;
        supportTime = double.NegativeInfinity;
        Vector3 supportChange = ResolveGravity(gravityStep, support, groundSupport * seconds,
            out bool canStand, out Vector3 landingRecovery);
        standingNormal = canStand ? support : Vector3.zero;
        Vector3 plane = support == Vector3.zero ? Vector3.up : support;
        if (canStand)
        {
            // 零摩擦胶囊不会自行耗散水平冲量。单独限幅回收实速中的残差，
            // 不把推力并入玩家速度，也不在着地时重复扣除沿坡重力。
            var external = Vector3.ProjectOnPlane(preStepVelocity - landingRecovery - movementVelocity, plane);
            supportChange -= Vector3.ClampMagnitude(external, externalDeceleration * seconds);
        }
        return new MotionStep(seconds, Forward, plane, movementVelocity, canStand, supportChange);
    }

    // 每个固定步只提交一次主动和支撑增量，角速度在刚体入口统一换算为弧度。
    internal void ApplyStep(in MotionStep step, in MotionChange change)
    {
        movementVelocity = change.Velocity;
        body.AddForce(change.Delta + step.SupportChange, ForceMode.VelocityChange);
        SetYawRate(change.TurnRate);
    }

    private void SetYawRate(float degrees)
    {
        float yaw = degrees * Mathf.Deg2Rad;
        // 定向转身可超过刚体默认角速度上限。
        if (Mathf.Abs(yaw) > body.maxAngularVelocity) body.maxAngularVelocity = Mathf.Abs(yaw);
        body.angularVelocity = Vector3.up * yaw;
    }

    // 根据接触校正已被碰撞挡住的移动分量，并从脚下承重接触中选取支撑面。
    private Vector3 ReadSupport(Vector3 freeVelocity)
    {
        Vector3 center = body.worldCenterOfMass;
        Vector3 support = Vector3.zero;
        float bestUp = 0.001f; // 排除竖墙法线中的浮点误差。
        for (int i = contacts.Count - 1; i >= 0; i--)
        {
            ContactPoint contact = contacts[i];
            Collider other = contact.otherCollider;
            if (!other || !other.enabled || !other.gameObject.activeInHierarchy)
            {
                contacts.RemoveAt(i);
                continue;
            }

            Vector3 normal = contact.normal;
            // 求解后可能带有微小的离墙速度，仍须丢弃已被挡下的主动法向分量。
            if (Vector3.Dot(movementVelocity, normal) < 0f)
                movementVelocity = Vector3.ProjectOnPlane(movementVelocity, normal);
            if (Vector3.Dot(freeVelocity, normal) > 0f)
                continue;
            if (Vector3.Dot(gravityVelocity, normal) < 0f)
                gravityVelocity = Vector3.ProjectOnPlane(gravityVelocity, normal);
            if (contact.point.y < center.y && normal.y > bestUp)
            {
                support = normal;
                bestUp = normal.y;
            }
        }
        return support;
    }

    // 求支撑的速度变化，并向移动逻辑提供可站稳判定和本步收回的沿坡重力速度。
    private Vector3 ResolveGravity(Vector3 gravityStep, Vector3 support, float supportBudget,
        out bool canStand, out Vector3 landingRecovery)
    {
        canStand = false;
        landingRecovery = Vector3.zero;
        if (support == Vector3.zero)
        {
            gravityVelocity += gravityStep;
            return Vector3.zero;
        }

        Vector3 alongSlope = Vector3.ProjectOnPlane(gravityStep, support);
        Vector3 held = Vector3.ClampMagnitude(alongSlope, supportBudget);
        gravityVelocity = Vector3.ProjectOnPlane(gravityVelocity, support);
        canStand = alongSlope.sqrMagnitude <= supportBudget * supportBudget;
        if (!canStand)
        {
            gravityVelocity += alongSlope - held;
            return -held;
        }

        // 只收回已记录且仍在刚体中同向存在的重力速度，避免反向拉动或吞掉额外推力。
        Vector3 direction = gravityVelocity.normalized;
        float remaining = Vector3.Dot(body.velocity - movementVelocity, direction);
        landingRecovery = direction * Mathf.Clamp(remaining, 0f, gravityVelocity.magnitude);
        gravityVelocity = Vector3.zero;
        return -held - landingRecovery;
    }

    // 路线转速只描述同向弧线，起步和直接反向不产生弧线权重。
    private float TravelTurnRate(Vector3 velocity)
    {
        Vector3 before = preStepVelocity;
        before.y = velocity.y = 0f;
        float dot = Vector3.Dot(before, velocity);
        if (stepSeconds <= 0f || before.sqrMagnitude < 0.01f || velocity.sqrMagnitude < 0.01f || dot <= 0f)
            return 0f;
        return Mathf.Atan2(Vector3.Cross(before, velocity).y, dot) * Mathf.Rad2Deg / stepSeconds;
    }

    // 和刚体插值使用同一对物理端点。高帧率下重复读取不会消费或推进物理状态。
    public MotionSnapshot ReadMotion() => ReadMotion(false);

    // 上传时与刚体位置同取物理端点，避免混入渲染插值造成的速度和朝向误差。
    internal MotionSnapshot ReadMotion(bool solvedEndpoint)
    {
        Vector3 solved = body.velocity;
        bool interpolate = !solvedEndpoint && stepSeconds > 0f && body.interpolation == RigidbodyInterpolation.Interpolate;
        float t = interpolate ? Mathf.Clamp01((float)(Time.timeAsDouble - Time.fixedTimeAsDouble) / stepSeconds) : 1f;
        Vector3 velocity = Vector3.Lerp(preStepVelocity, solved, t);
        Quaternion rotation = interpolate ? Quaternion.Slerp(preStepRotation, body.rotation, t) : body.rotation;
        Vector3 forward = rotation * Vector3.forward;
        Vector3 local = Quaternion.Inverse(rotation) * velocity;
        float yaw = Mathf.Lerp(preStepYaw, body.angularVelocity.y, t) * Mathf.Rad2Deg;
        bool canStand = (standingNormal != Vector3.zero && contacts.Count > 0) || supportTime == Time.fixedTimeAsDouble;
        float speed = canStand ? Vector3.ProjectOnPlane(velocity, standingNormal).magnitude : 0f;
        bool blocked = false;
        if (canStand && speed <= MotionSnapshot.RestSpeed)
        {
            Vector3 tangent = Vector3.ProjectOnPlane(forward, standingNormal).normalized;
            foreach (var contact in contacts)
                if (Vector3.Dot(contact.normal, tangent) < -0.7f)
                {
                    blocked = true;
                    break;
                }
        }
        return new MotionSnapshot(local.x, local.z, yaw, canStand, speed, blocked, TravelTurnRate(solved), forward);
    }
}
