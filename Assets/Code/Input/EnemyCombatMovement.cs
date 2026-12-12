using UnityEngine;

// 依据交战距离选择接近、保持、侧移或后撤，并把目的地交给现有导航。
[System.Serializable]
internal sealed class EnemyCombatMovement
{
    // 固定一次侧移方向，接近和后撤分别在各自的停止距离释放。
    private enum Mode { Hold, Approach, Retreat, Strafe }

    [SerializeField, Min(0f)] private float retreatDistance = 5f;
    [SerializeField, Min(0f)] private float retreatStop = 7f;
    [SerializeField, Min(0f)] private float approachStop = 10f;
    [SerializeField, Min(0f)] private float approachDistance = 12f;
    [SerializeField, Min(0.8f)] private float strafeDistance = 2.5f;
    [SerializeField, Range(0f, 1f)] private float strafeChance = 0.55f;
    private Mode mode;
    private Vector3 goal;
    private bool hasGoal;
    private float retryAt;

    // 新遭遇从当前实际距离重新决定走位。
    internal void Reset()
    {
        mode = Mode.Hold;
        hasGoal = false;
        retryAt = 0f;
    }

    // 以最后可见位置决定距离，移动方向和角色正在跟瞄的方向独立。
    internal Vector3 Move(EnemyRoute route, Vector3 position, Vector3 target, Vector3 forward,
        bool visible, bool burstFinished, float seconds)
    {
        Vector3 offset = Vector3.ProjectOnPlane(target - position, Vector3.up);
        float distance = offset.magnitude;
        Vector3 toward = distance > 0.001f ? offset / distance : forward;
        Mode next = mode;
        if (distance < retreatDistance) next = Mode.Retreat;
        else if (distance > approachDistance) next = Mode.Approach;
        else if (mode == Mode.Retreat && distance >= retreatStop ||
                 mode == Mode.Approach && distance <= approachStop) next = Mode.Hold;
        if (next == Mode.Hold && visible && burstFinished && Random.value < strafeChance)
            next = Mode.Strafe;
        if (next != mode)
        {
            mode = next;
            hasGoal = false;
            retryAt = 0f;
            route.Reset();
        }
        if (mode == Mode.Hold) return Vector3.zero;
        if (mode == Mode.Approach)
            return route.Move(position, target - toward * Mathf.Max(0f, approachStop - 0.5f), seconds, out _);

        if (mode == Mode.Retreat && hasGoal && Vector3.Dot(goal - position, toward) > 0f)
            hasGoal = false;
        if (!hasGoal)
        {
            if (Time.time < retryAt) return Vector3.zero;
            if (mode == Mode.Retreat)
                hasGoal = route.TryLocalStep(position, -toward * Mathf.Max(1f, retreatStop + 0.5f - distance), out goal);
            else
            {
                Vector3 side = Vector3.Cross(Vector3.up, toward) * strafeDistance;
                if (Random.value < 0.5f) side = -side;
                hasGoal = route.TryLocalStep(position, side, out goal) || route.TryLocalStep(position, -side, out goal);
            }
            if (!hasGoal)
            {
                if (mode == Mode.Strafe) mode = Mode.Hold;
                retryAt = Time.time + 0.6f;
                return Vector3.zero;
            }
            route.Reset();
        }
        Vector3 movement = route.Move(position, goal, seconds, out bool stopped);
        if (stopped)
        {
            hasGoal = false;
            retryAt = Time.time + 0.6f;
            if (mode == Mode.Strafe) mode = Mode.Hold;
        }
        return movement;
    }
}
