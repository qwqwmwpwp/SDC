using UnityEngine;
using UnityEngine.SceneManagement;

// 只检查固定步结果的可达范围。客户端本地可能已经切换目标，不能用末帧目标重算整段移动。
internal readonly struct MotionLimits
{
    private readonly float freeSpeed, aimSpeed, acceleration, turnRate;
    internal float Speed => Mathf.Max(freeSpeed, aimSpeed);

    // 每次校验读取角色当前配置，调速和转向规则无需另行复制。
    internal MotionLimits(Player actor)
    {
        freeSpeed = Mathf.Max(actor.WalkSpeed, actor.RunSpeed);
        aimSpeed = actor.AimSpeedLimit;
        acceleration = actor.AccelerationLimit;
        turnRate = actor.TurnRateLimit;
    }

    private static float Horizontal(Vector3 value) => new Vector2(value.x, value.z).magnitude;

    // 使用正向范围判断同时排除 NaN、无穷值和未知枚举。上身进度与世界方向不能影响角色尺度。
    private bool Valid(in MotionState state)
    {
        float target = state.Mode == MovementMode.Free ? freeSpeed : aimSpeed;
        return (state.Mode == MovementMode.Free || state.Mode == MovementMode.Directional) &&
            state.Target.magnitude <= target + 0.01f && Mathf.Abs(state.Target.y) <= 0.001f &&
            state.Facing.sqrMagnitude <= 1.01f && Mathf.Abs(state.Facing.y) <= 0.001f &&
            state.Aim.sqrMagnitude <= 1.01f && state.Phase >= 0f && state.Phase <= 1f &&
            Mathf.Abs(state.Yaw) <= 360f && Mathf.Abs(state.TurnRate) <= turnRate + 1f &&
            Mathf.Abs(state.TravelTurnRate) <= 91f / Time.fixedDeltaTime &&
            state.SurfaceSpeed >= 0f && state.SurfaceSpeed <= state.Velocity.magnitude + 0.01f;
    }

    internal bool Reachable(in MotionState from, in MotionState to, float seconds)
    {
        if (!Valid(to)) return false;
        Vector3 delta = to.Position - from.Position;
        float distance = Horizontal(delta);
        float previous = Horizontal(from.Velocity);
        float speed = Horizontal(to.Velocity);
        float verticalSpeed = Mathf.Max(Speed, Mathf.Abs(from.Velocity.y)) + Physics.gravity.magnitude * seconds;
        // 上坡速度受主动速度限制。持续下落可以超过跑速，但必须有相应的竖直位移。
        float downward = Mathf.Max(0f, -to.Velocity.y - Speed - Physics.gravity.magnitude * seconds);
        if (!(distance <= Mathf.Max(previous, Speed + 0.5f) * seconds + 0.025f &&
            Mathf.Abs(delta.y) <= verticalSpeed * seconds + 0.035f &&
            to.Velocity.y <= Speed + 0.75f && to.Velocity.y >= -verticalSpeed - 0.5f &&
            downward * seconds <= Mathf.Max(0f, -delta.y) + 0.035f &&
            Mathf.Abs(Mathf.DeltaAngle(from.Yaw, to.Yaw)) <= turnRate * seconds + 1f &&
            speed <= Mathf.Max(previous, Speed + 0.75f))) return false;

        // 撞墙允许法向速度瞬间消失。沿新路线只继承原速度在该方向的正分量，
        // 不限制突然减速，也不能把瞬间掉头伪装成等速直行。
        Vector3 direction = new Vector3(to.Velocity.x, 0f, to.Velocity.z).normalized;
        float inherited = Mathf.Max(0f, Vector3.Dot(from.Velocity, direction));
        float gain = acceleration * seconds + 0.45f;
        if (speed > inherited + gain || distance > (previous + gain) * seconds + 0.025f) return false;

        // 不能一边上报向前奔跑，一边沿相反路线移动。用两端较大的投影容纳中途碰撞和急停。
        Vector3 travel = new Vector3(delta.x, 0f, delta.z).normalized;
        float along = Mathf.Max(Vector3.Dot(from.Velocity, travel), Vector3.Dot(to.Velocity, travel));
        if (distance > (Mathf.Max(0f, along) + gain) * seconds + 0.025f) return false;

        // 同一物理步可以抬枪或改变输入，不能借重复采样反复获得距离和转速容差。
        return seconds > 0f || delta.sqrMagnitude < 0.000001f &&
            (to.Velocity - from.Velocity).sqrMagnitude < 0.0001f &&
            Mathf.Abs(Mathf.DeltaAngle(from.Yaw, to.Yaw)) < 0.01f;
    }
}

// 主机和拥有者纠偏都按预制体的站姿胶囊检查整段路线。角色位置存在网络时差，
// 其他角色和布娃娃由现场物理解算，不作为场景中的固定墙面。
internal sealed class MotionPath
{
    private readonly PhysicsScene scene;
    private readonly int mask;
    private readonly Vector3 bottom, top;
    private readonly float radius;
    private readonly Collider[] overlaps = new Collider[1];

    internal MotionPath(CapsuleCollider capsule)
        : this(capsule, capsule ? capsule.gameObject.scene.GetPhysicsScene() : default) { }

    // 远方巡逻只借用模板的胶囊尺寸，物理查询始终发生在本局场景内。
    internal MotionPath(CapsuleCollider capsule, PhysicsScene scene)
    {
        if (!capsule) return;
        Transform root = capsule.transform;
        this.scene = scene;
        int characterLayers = LayerMask.GetMask("CharacterMotor", "CharacterHurtbox", "CharacterRagdoll");
        for (int layer = 0; layer < 32; layer++)
            if ((characterLayers & (1 << layer)) == 0 && !Physics.GetIgnoreLayerCollision(root.gameObject.layer, layer))
                mask |= 1 << layer;

        Vector3 scale = root.lossyScale;
        Vector3 center = Vector3.Scale(capsule.center, scale);
        float size = capsule.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float line = Mathf.Max(0f, capsule.height * Mathf.Abs(scale.y) * 0.5f - size);
        bottom = center - Vector3.up * line;
        top = center + Vector3.up * line;
        radius = Mathf.Max(0.001f, size - 0.035f); // 留出脚底接触和沿墙滑动的求解误差。
    }

    // 导航网格的栅格高度可能略高于真实地面，落点沿竖直方向贴回可站立的地表。
    internal bool TryFloor(Vector3 point, out Vector3 feet)
    {
        feet = point;
        if (!scene.Raycast(point + Vector3.up * .4f, Vector3.down, out var hit, .8f, mask,
            QueryTriggerInteraction.Ignore) || hit.normal.y <= .5f) return false;
        feet = hit.point + Vector3.up * .01f;
        return true;
    }

    internal bool Clear(Vector3 start, Vector3 end)
    {
        if (radius <= 0f) return false;
        Vector3 travel = end - start;
        float distance = travel.magnitude;
        if (distance > 0.0001f && scene.CapsuleCast(start + bottom, start + top, radius,
            travel / distance, out _, distance, mask, QueryTriggerInteraction.Ignore)) return false;
        // 扫掠可能从重叠处开始，单独拒绝陷进障碍物的落点。
        return scene.OverlapCapsule(end + bottom, end + top, radius, overlaps, mask,
            QueryTriggerInteraction.Ignore) == 0;
    }

    internal bool NearGround(Vector3 position) => radius > 0f &&
        scene.SphereCast(position + bottom + Vector3.up * 0.06f, radius, Vector3.down,
            out var hit, 0.19f, mask, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.5f;
}
