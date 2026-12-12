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

// 管理角色的主动移动、地面制动和沿坡重力。
public sealed class CharacterPhysics
{
    private readonly Rigidbody body;
    private readonly List<ContactPoint> contacts = new List<ContactPoint>(8);
    private Vector3 movementVelocity; // 主动移动的速度记录，松手站稳时同步为制动后的实际切向速度。
    private Vector3 gravityVelocity; // 尚未被支撑抵消的重力增量，用于着地交接。
    private Vector3 standingNormal; // 最近物理步确认可以站稳的支撑法线。
    private int recentTurnSide;
    private float turnMemorySeconds;
    private Vector3 preStepVelocity;
    private float pendingStepSeconds, travelTurnRate;
    public MotionTarget Target { private get; set; }
    public Vector3 Forward => body.rotation * Vector3.forward;

    // 绑定竖直角色根节点上的刚体。
    public CharacterPhysics(Rigidbody body) => this.body = body;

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
        recentTurnSide = 0;
        turnMemorySeconds = 0f;
        movementVelocity = Vector3.zero;
        gravityVelocity = Vector3.zero;
        standingNormal = Vector3.zero;
        pendingStepSeconds = travelTurnRate = 0f;
    }

    // 按移动目标与承重状态选择制动速度，将本步移动和支撑的速度变化一次提交给刚体。
    public void Step(float seconds, float acceleration, float resistance, float groundSupport, float turnRate)
    {
        preStepVelocity = body.velocity;
        pendingStepSeconds = seconds;
        Vector3 gravityStep = body.useGravity ? Physics.gravity * seconds : Vector3.zero;
        Vector3 support = ReadSupport(body.velocity + gravityStep);
        Vector3 supportChange = ResolveGravity(gravityStep, support, groundSupport * seconds,
            out bool canStand, out Vector3 landingRecovery);
        standingNormal = canStand ? support : Vector3.zero;
        Vector3 plane = support == Vector3.zero ? Vector3.up : support;
        Vector3 target = Target.Velocity;
        bool brakeOnGround = canStand && target == Vector3.zero;

        // 松手时读取上一步物理解算的实际速度；若本步正回收落地残速，只同步速度，下一步再制动。
        Vector3 source = brakeOnGround ? body.velocity - landingRecovery : movementVelocity;
        Vector3 previous = Vector3.ProjectOnPlane(source, plane);
        float brakeStep = brakeOnGround && landingRecovery.sqrMagnitude > 0f ? 0f : resistance * seconds;
        movementVelocity = Vector3.MoveTowards(previous, Vector3.zero, brakeStep);
        if (target != Vector3.zero)
        {
            Vector3 direction = Vector3.ProjectOnPlane(target, plane).normalized;
            movementVelocity = Vector3.MoveTowards(movementVelocity, direction * target.magnitude, acceleration * seconds);
        }

        body.AddForce(movementVelocity - previous + supportChange, ForceMode.VelocityChange);
        Turn(seconds, turnRate);
    }

    // 终止动作静止后让刚体自然休眠，外力唤醒时只保留地面支撑。
    internal void StepPassive(float seconds, float groundSupport)
    {
        if (body.IsSleeping() || !body.useGravity) return;
        Vector3 gravityStep = Physics.gravity * seconds;
        Vector3 support = ReadSupport(body.velocity + gravityStep);
        Vector3 change = ResolveGravity(gravityStep, support, groundSupport * seconds, out _, out _);
        if (change != Vector3.zero) body.AddForce(change, ForceMode.VelocityChange);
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

    // 按最新目标限速转身，仅在正后方附近用近期转向消除左右歧义。
    private void Turn(float seconds, float turnRate)
    {
        turnMemorySeconds = Mathf.Max(0f, turnMemorySeconds - seconds);
        float angle = Target.Facing.sqrMagnitude > 0f ? Vector3.SignedAngle(Forward, Target.Facing, Vector3.up) : 0f;
        if (Mathf.Abs(angle) >= 177f)
        {
            int side = turnMemorySeconds > 0f ? recentTurnSide : 1;
            if (Mathf.Sign(angle) != side)
                angle += side * 360f;
        }
        float yaw = Mathf.Clamp(angle / seconds, -turnRate, turnRate);
        if (Mathf.Abs(yaw) > 20f)
        {
            recentTurnSide = yaw < 0f ? -1 : 1;
            turnMemorySeconds = 0.5f;
        }
        body.angularVelocity = Vector3.up * (yaw * Mathf.Deg2Rad);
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
