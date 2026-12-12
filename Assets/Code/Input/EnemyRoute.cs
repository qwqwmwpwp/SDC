using UnityEngine;
using UnityEngine.AI;

// 沿导航拐点提供水平移动输入，由角色刚体完成转向、移动和制动。
internal sealed class EnemyRoute
{
    private readonly NavMeshPath path = new NavMeshPath();
    private Vector3[] corners = System.Array.Empty<Vector3>();
    private Vector3 goal;
    private int corner;
    private float closest, stalled, nextPlan;
    private bool planned, retried;

    // 目标切换时丢弃旧路径，下一次移动从角色实际位置重新规划。
    internal void Reset()
    {
        planned = false;
        retried = false;
    }

    // 在同一片导航面上截取可直达的短位移，贴墙时允许使用阻挡前的余量。
    internal bool TryLocalStep(Vector3 position, Vector3 offset, out Vector3 destination)
    {
        destination = position;
        if (!NavMesh.SamplePosition(position, out var start, 1.2f, NavMesh.AllAreas)) return false;
        Vector3 end = start.position + offset;
        if (NavMesh.Raycast(start.position, end, out var hit, NavMesh.AllAreas))
            end = hit.position - offset.normalized * 0.25f;
        if (!NavMesh.SamplePosition(end, out var sample, 0.65f, NavMesh.AllAreas) ||
            NavMesh.Raycast(start.position, sample.position, out _, NavMesh.AllAreas) ||
            Vector3.Dot(sample.position - position, offset.normalized) < 0.75f) return false;
        destination = sample.position;
        return true;
    }

    // 到达终点、部分路径末端或持续受阻时返回零输入，并允许决策层结束调查。
    internal Vector3 Move(Vector3 position, Vector3 destination, float seconds, out bool stopped)
    {
        if (!planned || ((destination - goal).sqrMagnitude > 0.25f && Time.time >= nextPlan))
        {
            retried = false;
            Plan(position, destination);
        }

        while (corner < corners.Length)
        {
            Vector3 offset = Vector3.ProjectOnPlane(corners[corner] - position, Vector3.up);
            float distance = offset.magnitude;
            if (distance <= 0.22f)
            {
                corner++;
                ResetProgress();
                continue;
            }

            if (distance < closest - 0.06f)
            {
                closest = distance;
                stalled = 0f;
            }
            else stalled += seconds;

            if (stalled >= 1.5f)
            {
                if (retried) break;
                retried = true;
                Plan(position, destination);
                continue;
            }

            stopped = false;
            float strength = corner == corners.Length - 1 ? Mathf.Clamp01(distance / 0.9f) : 1f;
            return offset.normalized * strength;
        }

        stopped = true;
        return Vector3.zero;
    }

    // 从实际脚下采样导航面，保留部分路径；目标在网外时取朝目标方向可达的边界。
    private void Plan(Vector3 position, Vector3 destination)
    {
        planned = true;
        goal = destination;
        nextPlan = Time.time + 0.25f;
        corners = System.Array.Empty<Vector3>();
        corner = 0;
        ResetProgress();
        if (!NavMesh.SamplePosition(position, out var start, 1.2f, NavMesh.AllAreas)) return;
        Vector3 end;
        if (NavMesh.SamplePosition(destination, out var sampled, 1.2f, NavMesh.AllAreas))
            end = sampled.position;
        else if (NavMesh.Raycast(start.position, destination, out var boundary, NavMesh.AllAreas))
            end = boundary.position;
        else return;

        if (NavMesh.CalculatePath(start.position, end, NavMesh.AllAreas, path) &&
            path.status != NavMeshPathStatus.PathInvalid)
            corners = path.corners;
    }

    // 切换拐点时重新计量向该点的实际接近量。
    private void ResetProgress()
    {
        closest = float.PositiveInfinity;
        stalled = 0f;
    }
}
