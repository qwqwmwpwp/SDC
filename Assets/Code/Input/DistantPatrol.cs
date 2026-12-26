using UnityEngine;
using UnityEngine.AI;

// 只有普通巡逻允许降频。可见时只降低路线决策频率，无人观察时再用短步取代逐物理步的运动。
internal sealed class DistantPatrol
{
    private enum Tier { Full, Visible, Hidden }
    private const double Interval = 0.2;
    private const float Margin = 5f;
    private readonly Player actor;
    private readonly EnemyInputPipeline source;
    private readonly float combatRadius, viewRadius;
    private MotionPath path;
    private double next, last;
    private Tier tier;
    internal bool Active => tier == Tier.Hidden; // 胶囊低频步进已接管刚体。
    internal bool Visible => tier == Tier.Visible; // 可见的简化巡逻继续执行正常物理步。
    internal Vector3 Direction { get; private set; }

    internal DistantPatrol(Player actor, EnemyInputPipeline source, float combatDistance, float viewDistance)
    {
        this.actor = actor;
        this.source = source;
        combatRadius = Mathf.Max(combatDistance, source.SightRange + Margin);
        viewRadius = viewDistance + Margin;
    }

    // 断线后的活人仍可受击。死亡后只保留本机或仍在接收战场的观察者，尸体不参与交互。
    private Tier Select(Vector3 origin)
    {
        float combat = combatRadius + (tier == Tier.Full ? Margin : 0f);
        float view = viewRadius + (Active ? 0f : Margin);
        var result = Tier.Hidden;
        var actors = actor.BattleActors;
        for (int i = 0; i < actors.Count; i++)
        {
            var other = actors[i];
            if (!other || other == actor || !other.isActiveAndEnabled) continue;
            float distance = (other.InteractionPosition - origin).sqrMagnitude;
            if (other.IsBot)
            {
                // 两条巡逻线交叉时提前交还物理，避免两个简化步进的胶囊重叠。
                float separation = 1f + (actor.WalkSpeed + other.WalkSpeed) * .4f;
                if (!other.IsDead && distance <= separation * separation) return Tier.Full;
                continue;
            }
            if (!other.IsDead && distance <= combat * combat) return Tier.Full;
            if (distance <= view * view && other.IsObserver) result = Tier.Visible;
        }
        return result;
    }

    internal bool Advance(CharacterPhysics motor, in BehaviorPlan plan, bool injured)
    {
        if (injured || plan.Impact.Damage > 0f || plan.Selection.HasValue || plan.Target.Upper != null ||
            actor.CurrentBehaviors.Upper != null || actor.RaisePhase > 0f || !source || !source.isActiveAndEnabled ||
            actor.Input.SourceAt(0) != source || !source.Patrolling)
        {
            Wake(motor);
            return false;
        }

        double now = Time.timeAsDouble;
        if (now < next) return tier != Tier.Full;
        next = now + Interval;
        var desired = Select(motor.MotorPosition);
        float elapsed = tier == Tier.Full ? Time.deltaTime : Mathf.Min((float)(now - last), .4f);
        last = now;
        if (desired != Tier.Hidden)
        {
            if (Active) Wake(motor);
            tier = desired;
            if (!Visible) return false;
            Direction = source.PatrolStep(elapsed);
            return true;
        }

        if (!Active)
        {
            if (!motor.Supported)
            {
                Wake(motor);
                return false;
            }
            path ??= new MotionPath(motor.Capsule);
            actor.ResetMovement(false);
            motor.SetReplica(true, motor.MotorPosition, motor.MotorYaw, default, 0f, true);
            tier = Tier.Hidden;
            return true;
        }

        // 只沿同一导航面走一个短步，防止卡帧或楼层重叠时跨墙。无法落脚交还常规解算。
        Vector3 direction = source.PatrolStep(elapsed);
        if (direction.sqrMagnitude < .0001f) return true;
        var origin = motor.MotorPosition;
        Vector3 goal = origin + direction * (actor.WalkSpeed * elapsed);
        if (!NavMesh.SamplePosition(goal, out var sample, .45f, NavMesh.AllAreas) ||
            NavMesh.Raycast(origin, sample.position, out _, NavMesh.AllAreas) ||
            !path.Clear(origin, sample.position) || !path.NearGround(sample.position))
        {
            Wake(motor);
            return false;
        }
        float yaw = Mathf.MoveTowardsAngle(motor.MotorYaw, Quaternion.LookRotation(direction).eulerAngles.y,
            actor.TurnRate * elapsed);
        motor.Place(sample.position, yaw);
        return true;
    }

    internal void Wake(CharacterPhysics motor)
    {
        if (Active) motor.SetReplica(false, motor.MotorPosition, motor.MotorYaw, default, 0f, true);
        tier = Tier.Full;
    }
}
