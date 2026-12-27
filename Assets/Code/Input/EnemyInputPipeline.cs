using UnityEngine;
using RPG4.LoadoutTemplate;
using SDC.Events;

// 把敌人的目击记忆、走位和扳机决策转换为共用的角色输入。
[DisallowMultipleComponent]
public sealed class EnemyInputPipeline : CharacterInputPipeline
{
    // 区分沿路线巡逻、短暂目击、确认目标和前往最后可见位置。
    private enum State { Patrol, Alert, Engage, Investigate }

    private System.Collections.Generic.IReadOnlyList<Player> candidates;
    private Transform[] patrolPoints;
    private Player observedPlayer;

    // 观察对象和巡逻路线由当前战场提供。
    internal override bool Bind(in CharacterInputSetup setup)
    {
        if (!setup.AllowsAI) return false;
        candidates = setup.Actors;
        patrolPoints = setup.PatrolPoints;
        return true;
    }

    [SerializeField, Min(0.1f)] private float sightRange = 18f;
    [SerializeField, Range(1f, 180f)] private float fieldOfView = 110f;
    [SerializeField, Min(0.01f)] private float confirmSeconds = 0.75f;
    [SerializeField, Min(0.01f)] private float forgetSeconds = 2f;
    [SerializeField, Min(0f)] private float searchSeconds = 2f;
    [SerializeField, Min(1f)] private float aimDegreesPerSecond = 140f;
    [SerializeField, Range(0f, 90f)] private float fireAngle = 5f;
    [SerializeField, Range(0f, 90f)] private float stopFireAngle = 8f;
    [SerializeField] private Vector2 stopReaction = new Vector2(0.15f, 0.30f);
    [SerializeField] private EnemyCombatMovement combatMovement = new EnemyCombatMovement();
    [SerializeField] private EnemyFireControl fire = new EnemyFireControl();
    // 只有完全回到普通巡逻的 AI 可以简化；确认目标与丢失目标的计时不能跳过。
    internal bool Patrolling => state == State.Patrol && !recognized && confirmation <= 0f;
    internal float SightRange => sightRange;
    internal Vector3 PatrolStep(float elapsed) => Move(elapsed);

    // 保存的是下一处目标，重新绑定时从实际脚下重新规划剩余路程。
    internal int Waypoint
    {
        get => waypoint;
        set
        {
            waypoint = patrolPoints is { Length: > 0 } ? Mathf.Clamp(value, 0, patrolPoints.Length - 1) : 0;
            route?.Reset();
        }
    }

    private const float EyeHeight = 1.55f;
    private EnemyRoute route;
    private Player owner;
    private EventSubscription inventoryChanges;
    private int lastCollect = -1;
    private double stopFireAt = -1d;
    private bool aligned;
    private RaycastHit[] hits = new RaycastHit[8];
    private State state;
    private int waypoint;
    private float confirmation, searched;
    private bool recognized;
    private Vector3 lastSeenFeet, lastSeenPoint, aimDirection;

    private bool Available(Player target) => target && target.isActiveAndEnabled && !target.IsDead &&
        target != owner && target.Faction != owner.Faction;
    public override bool AllowsShotCommit => base.AllowsShotCommit && fire.AllowsShot && owner &&
        owner.Combat != null && owner.Combat.WeaponChangedFrame != Time.frameCount;

    // 在主线程绑定本角色和独享导航查询。
    private void Awake()
    {
        route = new EnemyRoute();
        owner = GetComponent<Player>();
    }

    // 只在订阅时读取库存地址，运行时从战斗模块取得武器状态。
    private void OnEnable()
    {
        if (TryGetComponent(out CharacterEquipment equipment) && equipment.Role != null)
            inventoryChanges = EventBus.Global.Subscribe<LoadoutCommitRecord>(
                LoadoutChannels.Committed, equipment.Role, this, OnInventoryChanged);
    }

    // 角色库存发布提交后重新允许检查补给。
    private void OnInventoryChanged(LoadoutCommitRecord commit) => fire.InventoryChanged();

    // 先更新本次目击和瞄向，再分别提交武器输入和世界移动方向。
    public override void Collect(Vector3 characterForward, ref CharacterInputFrame frame)
    {
        float seconds = Time.deltaTime;
        var combat = owner ? owner.Combat : null;
        bool resumed = lastCollect != Time.frameCount - 1;
        // 上次采集后即使卸下又装回同一支枪，也不能延续先前的点射计数。
        if (resumed || combat != null && combat.WeaponChangedFrame >= lastCollect) fire.Reset();
        if (resumed) aligned = false;
        lastCollect = Time.frameCount;
        bool visible = FindTarget(characterForward);
        bool available = Available(observedPlayer);
        if (!available)
        {
            SetState(State.Patrol);
            confirmation = 0f;
            recognized = false;
        }
        UpdateContact(visible, seconds);
        frame.WantsWalk = true;
        frame.ViewForward = characterForward;
        frame.WantsAim = available && (state == State.Engage || state == State.Investigate && recognized);
        var aimPoint = UpdateAim(characterForward, seconds, ref frame);

        var status = combat != null && combat.WeaponChangedFrame != Time.frameCount ? combat.Status : default;
        bool burstFinished = fire.Collect(status, state == State.Engage, visible, aligned, ref frame);
        Ray? sight = aimPoint.HasValue && fire.AllowsShot
            ? new Ray(transform.position + Vector3.up * EyeHeight, aimDirection) : (Ray?)null;
        View = new ViewIntent(aimPoint, sight);
        frame.MoveDirection = state == State.Engage
            ? combatMovement.Move(route, transform.position, lastSeenFeet, characterForward, visible, burstFinished, seconds)
            : Move(seconds);
    }

    // 用同一受限角速度更新姿态和观察射线，以不同的进入、退出误差稳定开火许可。
    private Vector3? UpdateAim(Vector3 forward, float seconds, ref CharacterInputFrame frame)
    {
        if (!frame.WantsAim)
        {
            aimDirection = forward;
            aligned = false;
            return null;
        }
        Vector3 eye = transform.position + Vector3.up * EyeHeight;
        Vector3 offset = lastSeenPoint - eye;
        if (offset.sqrMagnitude < 0.0001f)
        {
            aligned = false;
            return null;
        }
        if (aimDirection.sqrMagnitude < 0.001f) aimDirection = forward;
        aimDirection = Vector3.RotateTowards(aimDirection, offset.normalized,
            aimDegreesPerSecond * Mathf.Deg2Rad * seconds, 0f);
        frame.ViewForward = Vector3.ProjectOnPlane(aimDirection, Vector3.up).normalized;
        aligned = Vector3.Angle(aimDirection, offset) <= (aligned ? Mathf.Max(fireAngle, stopFireAngle) : fireAngle);
        return eye + aimDirection * offset.magnitude;
    }

    // 优先保持可见的当前目标。换人时不能沿用上一人的确认时间或已获准的扳机。
    private bool FindTarget(Vector3 forward)
    {
        if (Available(observedPlayer) && Observe(observedPlayer, forward)) return true;
        Player nearest = null;
        float best = float.PositiveInfinity;
        if (candidates == null) return false;
        for (int i = 0; i < candidates.Count; ++i)
        {
            var candidate = candidates[i];
            if (candidate == observedPlayer || !Available(candidate)) continue;
            float distance = (candidate.InteractionPosition - transform.position).sqrMagnitude;
            if (distance >= best || !Observe(candidate, forward)) continue;
            nearest = candidate;
            best = distance;
        }
        if (!nearest && (!observedPlayer || Available(observedPlayer))) return false;
        observedPlayer = nearest;
        SetState(State.Patrol);
        confirmation = 0f;
        recognized = aligned = false;
        stopFireAt = -1d;
        fire.Reset();
        owner.CancelWeaponInput();
        return nearest;
    }

    // 仅在视距、视锥与实体遮挡检查全部通过后发布新的目击位置。
    private bool Observe(Player candidate, Vector3 forward)
    {
        Transform target = candidate.transform;
        var observation = candidate.Observation;
        Vector3 point = observation.Target;
        Vector3 eye = transform.position + Vector3.up * EyeHeight;
        Vector3 ray = point - eye;
        float distance = ray.magnitude;
        if (distance < 0.001f || distance > sightRange || Vector3.Angle(forward, ray) > fieldOfView * 0.5f)
            return false;
        int count;
        while (true)
        {
            count = Physics.RaycastNonAlloc(eye, ray / distance, hits, distance,
                CharacterPhysics.GameplayMask, QueryTriggerInteraction.Ignore);
            if (count < hits.Length) break;
            System.Array.Resize(ref hits, hits.Length * 2);
        }
        for (int i = 0; i < count; i++)
        {
            Transform hit = hits[i].collider.transform;
            if (!hit.IsChildOf(transform) && !hit.IsChildOf(target)) return false;
        }
        lastSeenFeet = observation.Feet;
        lastSeenPoint = point;
        return true;
    }

    // 每次消失只采样一次停火延迟，位置立即冻结，识别记忆按独立时钟衰减。
    private void UpdateContact(bool visible, float seconds)
    {
        if (visible)
        {
            stopFireAt = -1d;
            confirmation = recognized ? 1f : Mathf.Min(1f, confirmation + seconds / confirmSeconds);
            recognized = confirmation >= 1f;
            SetState(recognized ? State.Engage : State.Alert);
        }
        else
        {
            confirmation = Mathf.Max(0f, confirmation - seconds / forgetSeconds);
            if (confirmation == 0f) recognized = false;
            if (state == State.Engage)
            {
                double now = Time.timeAsDouble;
                if (stopFireAt < 0d)
                {
                    float earliest = Mathf.Max(0f, stopReaction.x);
                    stopFireAt = now + Random.Range(earliest, Mathf.Max(earliest, stopReaction.y));
                }
                if (now >= stopFireAt) SetState(State.Investigate);
            }
            if (state == State.Alert && confirmation == 0f)
                SetState(State.Investigate);
        }
    }

    // 沿巡逻和调查路线移动，调查到达后观察，再回到被打断的巡逻路线。
    private Vector3 Move(float seconds)
    {
        if (state == State.Patrol)
        {
            if (patrolPoints is not { Length: > 0 }) return Vector3.zero;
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
        combatMovement.Reset();
        route.Reset();
    }

    // 停用输入管线时撤回瞄准并清除本次遭遇的记忆。
    private void OnDisable()
    {
        inventoryChanges.Dispose();
        if (owner && owner.Input.Contains(this)) owner.CancelWeaponInput();
        fire.Reset();
        combatMovement.Reset();
        aligned = false;
        stopFireAt = -1d;
        lastCollect = -1;
        state = State.Patrol;
        observedPlayer = null;
        recognized = false;
        confirmation = searched = 0f;
        waypoint = 0;
        aimDirection = Vector3.zero;
        route.Reset();
    }
}
