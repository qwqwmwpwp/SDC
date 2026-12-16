using System.Collections.Generic;
using UnityEngine;

// 保存最近物理步得到的局部水平速度和绕世界竖轴的转速。
public readonly struct MotionSnapshot
{
    public readonly float SideSpeed;
    public readonly float ForwardSpeed;
    public readonly float TurnRate;
    public readonly float TravelTurnRate; // 世界水平速度方向的转速，度/秒。
    public readonly bool CanStand, BlockedAtRest;
    public readonly float SurfaceSpeed; // 刚体求解后的沿支撑面速度，米/秒。

    // 以米每秒和度每秒记录动画所需的有符号运动量。
    public MotionSnapshot(float sideSpeed, float forwardSpeed, float turnRate, bool canStand = false,
        float surfaceSpeed = 0f, bool blockedAtRest = false, float travelTurnRate = 0f)
    {
        SideSpeed = sideSpeed;
        ForwardSpeed = forwardSpeed;
        TurnRate = turnRate;
        TravelTurnRate = travelTurnRate;
        CanStand = canStand;
        SurfaceSpeed = surfaceSpeed;
        BlockedAtRest = blockedAtRest;
    }
}

// 固定步的只读运动条件，沿面速度已剔除本步回收的落地残速。
internal readonly struct MotionStep
{
    internal readonly float Seconds;
    internal readonly Vector3 Forward, SupportChange;
    internal readonly bool CanStand, Recovering;
    private readonly Vector3 plane, active, actual;
    internal Vector3 ActiveVelocity => Vector3.ProjectOnPlane(active, plane);
    internal Vector3 SurfaceVelocity => Vector3.ProjectOnPlane(actual, plane);

    // 主动速度与刚体实速分别保存，供运动规则按当前控制方式选取计算起点。
    internal MotionStep(float seconds, Vector3 forward, Vector3 plane, Vector3 active, Vector3 velocity,
        bool canStand, Vector3 landingRecovery, Vector3 supportChange)
    {
        Seconds = seconds;
        Forward = forward;
        this.plane = plane;
        this.active = active;
        actual = velocity - landingRecovery;
        CanStand = canStand;
        Recovering = landingRecovery.sqrMagnitude > 0f;
        SupportChange = supportChange;
    }

    // 将目标投影到支撑面并保留目标速率，无支撑时使用水平面。
    internal Vector3 AlongSurface(Vector3 target) => Vector3.ProjectOnPlane(target, plane).normalized * target.magnitude;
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

// 负责刚体接触、承重与重力校正，统一应用已生效行为计算的运动变化。
public sealed class CharacterPhysics
{
    private readonly Rigidbody body;
    private readonly CharacterRagdoll ragdoll;
    internal bool MotorReleased { get; private set; }
    internal bool RagdollActive => MotorReleased && ragdoll?.Ready == true;
    internal Vector3 Position => RagdollActive ? ragdoll.Position : body.transform.position;
    internal Vector3 Velocity => body.velocity;

    // 死亡起势期间不再执行移动规则，直接查看最新接触，避免把陡坡或墙面当作脚下支撑。
    internal bool Supported
    {
        get
        {
            foreach (var contact in contacts)
                if (contact.otherCollider && contact.otherCollider.enabled &&
                    contact.otherCollider.gameObject.activeInHierarchy && contact.normal.y > 0.5f &&
                    contact.point.y < body.worldCenterOfMass.y && Vector3.Dot(body.velocity, contact.normal) < 0.5f)
                    return true;
            return false;
        }
    }

    private readonly List<ContactPoint> contacts = new List<ContactPoint>(8);
    private Vector3 movementVelocity; // 主动移动的速度记录，松手站稳时同步为制动后的实际切向速度。
    private Vector3 gravityVelocity; // 尚未被支撑抵消的重力增量，用于着地交接。
    private Vector3 standingNormal; // 最近物理步确认可以站稳的支撑法线。
    private Vector3 preStepVelocity;
    private float pendingStepSeconds, travelTurnRate;
    public Vector3 Forward => body.rotation * Vector3.forward;

    // 绑定竖直角色根节点上的刚体。
    public CharacterPhysics(Rigidbody body) => this.body = body;

    internal CharacterPhysics(Rigidbody body, CharacterRagdoll ragdoll) : this(body)
    {
        this.ragdoll = ragdoll;
        ragdoll.Bind(body.transform);
    }

    internal void SamplePose(bool releasing) => ragdoll?.Sample(body, releasing);

    // 交接前保持主刚体的实际运动。无有效骨架时保留主碰撞，避免角色穿出场景。
    internal void ReleaseMotor()
    {
        if (MotorReleased) return;
        MotorReleased = true;
        ResetMotion();
        if (ragdoll == null || !ragdoll.Ready) return;
        if (body.TryGetComponent<CapsuleCollider>(out var capsule)) capsule.enabled = false;
        body.interpolation = RigidbodyInterpolation.None;
        body.isKinematic = true;
        body.useGravity = false;
        ragdoll.Activate();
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
        movementVelocity = Vector3.zero;
        gravityVelocity = Vector3.zero;
        standingNormal = Vector3.zero;
        pendingStepSeconds = travelTurnRate = 0f;
    }

    // 先校正被碰撞挡住的速度，求出本步支撑条件与需要一并施加的重力补偿。
    internal MotionStep PrepareStep(float seconds, float groundSupport)
    {
        preStepVelocity = body.velocity;
        pendingStepSeconds = seconds;
        Vector3 gravityStep = body.useGravity ? Physics.gravity * seconds : Vector3.zero;
        Vector3 support = ReadSupport(preStepVelocity + gravityStep);
        Vector3 supportChange = ResolveGravity(gravityStep, support, groundSupport * seconds,
            out bool canStand, out Vector3 landingRecovery);
        standingNormal = canStand ? support : Vector3.zero;
        Vector3 plane = support == Vector3.zero ? Vector3.up : support;
        return new MotionStep(seconds, Forward, plane, movementVelocity, preStepVelocity,
            canStand, landingRecovery, supportChange);
    }

    // 每个固定步只提交一次主动和支撑增量，角速度在刚体入口统一换算为弧度。
    internal void ApplyStep(in MotionStep step, in MotionChange change)
    {
        movementVelocity = change.Velocity;
        body.AddForce(change.Delta + step.SupportChange, ForceMode.VelocityChange);
        body.angularVelocity = Vector3.up * (change.TurnRate * Mathf.Deg2Rad);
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
            if (Vector3.Dot(freeVelocity, normal) > 0f)
                continue;
            if (Vector3.Dot(movementVelocity, normal) < 0f)
                movementVelocity = Vector3.ProjectOnPlane(movementVelocity, normal);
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

    // 从最近一次物理步前后的水平速度读取路线转速，静止起步及原路反向均无弧线。
    private float ReadTravelTurnRate(Vector3 velocity)
    {
        if (pendingStepSeconds <= 0f) return travelTurnRate;
        Vector3 before = preStepVelocity;
        before.y = velocity.y = 0f;
        const float minimumSpeedSquared = 0.1f * 0.1f;
        float dot = Vector3.Dot(before, velocity);
        travelTurnRate = 0f;
        if (before.sqrMagnitude >= minimumSpeedSquared && velocity.sqrMagnitude >= minimumSpeedSquared && dot > 0f)
        {
            float cross = Vector3.Cross(before, velocity).y;
            travelTurnRate = Mathf.Atan2(cross, dot) * Mathf.Rad2Deg / pendingStepSeconds;
        }
        pendingStepSeconds = 0f;
        return travelTurnRate;
    }

    // 从求解后的速度读取局部位移、身体转向和同一物理步的路线转向。
    public MotionSnapshot ReadMotion()
    {
        Vector3 velocity = body.velocity;
        Vector3 local = Quaternion.Inverse(body.rotation) * velocity;
        bool canStand = standingNormal != Vector3.zero && contacts.Count > 0;
        float speed = canStand ? Vector3.ProjectOnPlane(body.velocity, standingNormal).magnitude : 0f;
        bool blocked = false;
        if (canStand && speed < 0.05f)
        {
            Vector3 forward = Vector3.ProjectOnPlane(Forward, standingNormal).normalized;
            foreach (var contact in contacts)
            {
                if (Vector3.Dot(contact.normal, forward) >= -0.7f)
                    continue;
                blocked = true;
                break;
            }
        }
        return new MotionSnapshot(local.x, local.z, body.angularVelocity.y * Mathf.Rad2Deg, canStand,
            speed, blocked, ReadTravelTurnRate(velocity));
    }
}
