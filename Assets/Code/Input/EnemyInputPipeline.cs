using UnityEngine;

// 把单个敌人的观察、遭遇记忆和巡逻路线转换为共用的角色输入。
[DisallowMultipleComponent]
public sealed class EnemyInputPipeline : CharacterInputPipeline
{
    // 区分沿路线巡逻、短暂目击、确认目标和前往最后可见位置。
    private enum State { Patrol, Alert, Engage, Investigate }

    [SerializeField] private Player observedPlayer;
    [SerializeField] private Transform[] patrolPoints = System.Array.Empty<Transform>();
    [SerializeField, Min(0.1f)] private float sightRange = 18f;
    [SerializeField, Range(1f, 180f)] private float fieldOfView = 110f;
    [SerializeField, Min(0.01f)] private float confirmSeconds = 0.75f;
    [SerializeField, Min(0.01f)] private float forgetSeconds = 2f;
    [SerializeField, Min(0f)] private float searchSeconds = 2f;
    [SerializeField, Min(1f)] private float aimDegreesPerSecond = 140f;
    private const float EyeHeight = 1.55f, TargetHeight = 1.15f;
    private EnemyRoute route;
    private RaycastHit[] hits = new RaycastHit[8];
    private State state;
    private int waypoint;
    private float confirmation, searched;
    private bool recognized;
    private Vector3 lastSeenFeet, lastSeenPoint, aimDirection;
    private Vector3? aimPoint;

    // 在主线程创建本角色独享的导航查询。
    private void Awake() => route = new EnemyRoute();

    // 推进一次目击与决策，登记本帧移动、观察和瞄准意愿。
    public override void Collect(Vector3 characterForward, ref CharacterInputFrame frame)
    {
        float seconds = Time.deltaTime;
        if (observedPlayer && observedPlayer.IsDead)
        {
            confirmation = 0f;
            recognized = false;
        }
        bool visible = Observe(characterForward);
        UpdateContact(visible, seconds);
        frame.WantsWalk = true;
        frame.WantsAim = recognized;
        frame.MoveDirection = Move(seconds);
        frame.ViewForward = characterForward;
        aimPoint = null;
        if (frame.WantsAim)
        {
            Vector3 eye = transform.position + Vector3.up * EyeHeight;
            Vector3 offset = lastSeenPoint - eye;
            if (aimDirection.sqrMagnitude < 0.001f) aimDirection = characterForward;
            aimDirection = Vector3.RotateTowards(aimDirection, offset.normalized,
                aimDegreesPerSecond * Mathf.Deg2Rad * seconds, 0f);
            frame.ViewForward = Vector3.ProjectOnPlane(aimDirection, Vector3.up).normalized;
            aimPoint = eye + aimDirection * Mathf.Max(0.1f, offset.magnitude);
        }
        else aimDirection = characterForward;
    }

    // 只交付本帧已决定的世界目标，保持记忆与瞄向各更新一次。
    public override void AfterBehaviorUpdate(Transform character, bool isAiming, bool needsAimPoint,
        bool needsSightLine, ref Vector3? point, ref Ray? sightLine)
    {
        if (needsAimPoint)
            point = aimPoint;
        if (needsSightLine)
            sightLine = aimPoint.HasValue ? new Ray(character.position + Vector3.up * EyeHeight, aimDirection) : (Ray?)null;
    }

    // 仅在视距、视锥与实体遮挡检查全部通过后发布新的目击位置。
    private bool Observe(Vector3 forward)
    {
        if (!observedPlayer || !observedPlayer.isActiveAndEnabled || observedPlayer.IsDead) return false;
        Transform target = observedPlayer.transform;
        Vector3 feet = target.position;
        Vector3 point = observedPlayer.ObservedPoint(feet + Vector3.up * TargetHeight);
        Vector3 eye = transform.position + Vector3.up * EyeHeight;
        Vector3 ray = point - eye;
        float distance = ray.magnitude;
        if (distance < 0.001f || distance > sightRange || Vector3.Angle(forward, ray) > fieldOfView * 0.5f)
            return false;
        int count;
        while (true)
        {
            count = Physics.RaycastNonAlloc(eye, ray / distance, hits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (count < hits.Length) break;
            System.Array.Resize(ref hits, hits.Length * 2);
        }
        for (int i = 0; i < count; i++)
        {
            Transform hit = hits[i].collider.transform;
            if (!hit.IsChildOf(transform) && !hit.IsChildOf(target)) return false;
        }
        lastSeenFeet = feet;
        lastSeenPoint = point;
        return true;
    }

    // 按可见时长积累确认，遮挡期间冻结位置并衰减确认记忆。
    private void UpdateContact(bool visible, float seconds)
    {
        if (visible)
        {
            confirmation = recognized ? 1f : Mathf.Min(1f, confirmation + seconds / confirmSeconds);
            recognized = confirmation >= 1f;
            SetState(recognized ? State.Engage : State.Alert);
        }
        else
        {
            confirmation = Mathf.Max(0f, confirmation - seconds / forgetSeconds);
            if (confirmation == 0f) recognized = false;
            if (state == State.Engage || (state == State.Alert && confirmation == 0f))
                SetState(State.Investigate);
        }
    }

    // 接敌时停步跟瞄，调查到达后原地观察，再回到被打断的巡逻路线。
    private Vector3 Move(float seconds)
    {
        if (state == State.Engage) return Vector3.zero;
        if (state == State.Patrol)
        {
            if (patrolPoints.Length == 0) return Vector3.zero;
            Transform next = patrolPoints[waypoint];
            Vector3 direction = Vector3.zero;
            bool stopped = true;
            if (next) direction = route.Move(transform.position, next.position, seconds, out stopped);
            if (stopped && patrolPoints.Length > 1)
            {
                waypoint = (waypoint + 1) % patrolPoints.Length;
                route.Reset();
            }
            return direction;
        }

        Vector3 movement = route.Move(transform.position, lastSeenFeet, seconds, out bool arrived);
        if (state == State.Alert) return movement * 0.45f;
        if (arrived)
        {
            searched += seconds;
            if (searched >= searchSeconds && !recognized) SetState(State.Patrol);
        }
        return movement;
    }

    // 进入新意图时清除旧路线和停留计时。
    private void SetState(State value)
    {
        if (state == value) return;
        state = value;
        searched = 0f;
        route.Reset();
    }

    // 停用输入管线时撤回瞄准并清除本次遭遇的记忆。
    private void OnDisable()
    {
        state = State.Patrol;
        recognized = false;
        confirmation = searched = 0f;
        waypoint = 0;
        aimPoint = null;
        aimDirection = Vector3.zero;
        route.Reset();
    }
}
