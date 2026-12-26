using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// 从实际脚下接到下一个巡逻点，再循环走完整路线。只保留折线与里程，不持有角色或场景节点。
internal sealed class PatrolJourney
{
    private readonly struct Corner
    {
        internal readonly Vector3 Feet;
        internal readonly int Goal;
        internal readonly double Distance;

        internal Corner(Vector3 feet, int goal, double distance)
        {
            Feet = feet;
            Goal = goal;
            Distance = distance;
        }
    }

    private readonly List<Corner> corners = new();
    private readonly Vector3[] goals;
    private readonly MotionPath path;
    private readonly float initialYaw, speed;
    private double started;
    private double loopStart, verified;
    private bool blocked;
    private double Length => corners[^1].Distance;
    internal Bounds Bounds { get; private set; }

    private PatrolJourney(float yaw, float speed, double now, int count, MotionPath path)
    {
        initialYaw = yaw;
        this.speed = speed;
        this.path = path;
        started = verified = now;
        goals = new Vector3[count];
    }

    internal static bool TryCreate(Vector3 feet, float yaw, int waypoint, Transform[] points, float speed,
        double now, CapsuleCollider capsule, PhysicsScene scene, out PatrolJourney journey)
    {
        journey = null;
        if (!capsule || !scene.IsValid() || speed < 0f || !float.IsFinite(speed)) return false;
        int count = points?.Length ?? 0;
        var path = new MotionPath(capsule, scene);
        if (!path.TryFloor(feet, out var origin) || !path.Clear(origin, origin)) return false;
        var result = new PatrolJourney(yaw, speed, now, count, path);
        result.corners.Add(new Corner(origin, waypoint, 0d));
        var bounds = new Bounds(origin, Vector3.zero);
        for (int i = 0; i < count; i++)
        {
            if (!points[i]) return false;
            result.goals[i] = points[i].position;
        }

        if (count > 0 && speed > 0f)
        {
            if ((uint)waypoint >= count || !NavMesh.SamplePosition(origin, out var start, .45f, NavMesh.AllAreas))
                return false;
            var nav = new NavMeshPath();
            // 首段只走一次。单点巡逻到达后原地等待，重复点不生成零长路段。
            for (int step = 0; step <= count; step++)
            {
                int goal = (waypoint + step) % count;
                if (!NavMesh.SamplePosition(result.goals[goal], out var end, .45f, NavMesh.AllAreas)) return false;
                if ((start.position - end.position).sqrMagnitude < .000001f) continue;
                if (!NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, nav) ||
                    nav.status != NavMeshPathStatus.PathComplete) return false;
                var route = nav.corners;
                if (route.Length == 0) return false;
                for (int i = 1; i < route.Length; ++i)
                {
                    var previous = result.corners[^1];
                    if (!path.TryFloor(route[i], out var next)) return false;
                    float length = Vector3.ProjectOnPlane(next - previous.Feet, Vector3.up).magnitude;
                    if (length < .001f) continue;
                    if (!result.Clear(previous.Feet, next)) return false;
                    result.corners.Add(new Corner(next, goal, previous.Distance + length));
                    bounds.Encapsulate(next);
                }
                if (step == 0) result.loopStart = result.Length;
                start = end;
                if (count == 1) break;
            }
        }
        result.Bounds = bounds;
        journey = result;
        return true;
    }

    internal void StartAt(double now) => started = verified = now;

    // 路点被移动到原包围盒之外时，也必须让旧路线失效。
    internal bool Matches(Transform[] points)
    {
        if ((points?.Length ?? 0) != goals.Length) return false;
        for (int i = 0; i < goals.Length; i++)
            if (!points[i] || points[i].position != goals[i]) return false;
        return true;
    }

    // 只在外部调度点复核经过的路段。长时间无人查询时，重复的圈只检查一次。
    internal bool Valid(double now)
    {
        if (blocked) return false;
        blocked = true;

        double from = DistanceAt(verified);
        double to = from + Math.Max(0d, now - verified) * speed;
        if (from >= Length)
        {
            var feet = corners[^1].Feet;
            if (!path.NearGround(feet) || !path.Clear(feet, feet)) return false;
        }
        else if (!ClearRange(from, to) || to > Length && !ClearRange(loopStart, loopStart + to - Length))
            return false;
        verified = now;
        blocked = false;
        return true;
    }

    private bool ClearRange(double from, double to)
    {
        for (int i = Next(from); i < corners.Count && corners[i - 1].Distance < to; ++i)
            if (!Clear(corners[i - 1].Feet, corners[i].Feet)) return false;
        return true;
    }

    private bool Clear(Vector3 a, Vector3 b) => !NavMesh.Raycast(a, b, out _, NavMesh.AllAreas) &&
        path.Clear(a, b) && path.NearGround(b);

    private double DistanceAt(double now)
    {
        double distance = Math.Max(0d, now - started) * speed;
        if (distance < Length) return distance;
        double loop = Length - loopStart;
        return loop > 0d ? loopStart + (distance - loopStart) % loop : Length;
    }

    // 查找首个尚未到达的拐点，恰在路点上的角色应朝向下一段。
    private int Next(double distance)
    {
        int lo = 1, hi = corners.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (corners[mid].Distance <= distance) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    // 路线失效时从最后一次确认的位置交还刚体，不能直接跳到障碍物另一侧。
    internal void Sample(double now, out Vector3 feet, out float yaw, out int waypoint, out Vector3 velocity)
    {
        double time = blocked ? verified : now;
        double distance = DistanceAt(time);
        int next = Next(distance);
        int index = Math.Min(next, corners.Count - 1);
        var end = corners[index];
        feet = end.Feet;
        waypoint = end.Goal;
        velocity = Vector3.zero;
        yaw = initialYaw;
        if (corners.Count == 1) return;
        var start = corners[index - 1];
        var direction = Vector3.ProjectOnPlane(end.Feet - start.Feet, Vector3.up).normalized;
        if (time > started) yaw = Quaternion.LookRotation(direction).eulerAngles.y;
        if (next == corners.Count) return;
        feet = Vector3.Lerp(start.Feet, end.Feet, (float)((distance - start.Distance) / (end.Distance - start.Distance)));
        if (!blocked) velocity = direction * speed;
    }
}
