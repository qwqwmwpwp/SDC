using UnityEngine;

// 独立驱动本角色的伤情、行为、刚体和表现，帧末提交依赖模型姿态的操作。
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(CharacterHealth), typeof(CharacterPlanPhase))]
[DefaultExecutionOrder(-5)]
public class Player : MonoBehaviour
{
    [SerializeField] private Animator modelAnimator;
    [UnityEngine.Serialization.FormerlySerializedAs("animationSet")]
    [SerializeField] private CharacterAnimationSet gaitSettings;
    [SerializeField, HideInInspector] private float gaitStartPhase; // 参考步态的左脚接地相位。
    [SerializeField, HideInInspector] private float gaitRightContactPhase;
    [SerializeField, HideInInspector] private RunStopTiming[] runStops; // 按左右制动脚从控制器派生。
    [SerializeField, HideInInspector] private RunTurnTiming[] runTurns;
    [SerializeField, HideInInspector] private InjuryMotionTiming[] injuryTimings;
    [SerializeField] private CharacterRagdoll ragdoll = new CharacterRagdoll();
    [SerializeField] private CharacterRigPose rigPose = new CharacterRigPose();
    [SerializeField] private CharacterInputPipeline[] inputPipelines = System.Array.Empty<CharacterInputPipeline>();
    [SerializeField, Min(0f)] private float walkSpeed = 2f;
    [SerializeField, Min(0f)] private float runSpeed = 5f;
    [SerializeField] private AimMovementSpeeds aimMovementSpeeds = new AimMovementSpeeds();
    [SerializeField, Min(0f)] private float acceleration = 14f;
    [UnityEngine.Serialization.FormerlySerializedAs("resistance")]
    [SerializeField, Min(0f)] private float braking = 12f;
    [SerializeField, Min(0f)] private float directionalAcceleration = 22f;
    [SerializeField, Min(0f)] private float directionalBraking = 20f;
    [SerializeField, Min(0f)] private float directionalTurnRate = 540f;
    [SerializeField, Min(0f), Tooltip("脚下支撑能够抵消的沿坡重力加速度（米/秒²）。")]
    private float groundSupport = 6f;
    [SerializeField, Min(0f), Tooltip("站稳后额外水平冲量的衰减率（米/秒²），独立于角色主动制动和坡面支撑。")]
    private float externalDeceleration = 6f;
    [SerializeField, Min(0f)] private float turnRate = 360f;
    [SerializeField, Min(0f)] private float poseFadeTime = 0.12f;

    private readonly CharacterPlanHandoff handoff = new CharacterPlanHandoff();
    private BehaviorPlanner planner;
    private BehaviorStateMachine stateMachine;
    private AttackBehavior attack;
    private CharacterInputControl controls;
    private MoveBehavior movement;
    private CharacterEquipment equipment;
    private CharacterWeaponExecution execution;
    private CharacterHealth health;
    private CharacterPhysics characterPhysics;
    private CharacterPosture posture;
    private CharacterAnimation characterAnimation;
    private StaggerBehavior stagger;
    private KnockdownBehavior knockdown;
    private readonly DeathBehavior death = new DeathBehavior();
    private CharacterView view;
    private readonly CharacterPoseState poseState = new CharacterPoseState();
    private readonly MoveRules moveRules = new MoveRules();
    private BehaviorOutput output; // 最后一次执行完成的结果，运动目标持续到下一次交接。

    private ICharacterSync sync;
    private ReactionDemand? receivedHit;
    private bool blockPending;
    internal uint ActorId { get; private set; }
    internal byte Model { get; private set; }
    internal int BotIndex { get; private set; } = -1;
    internal bool IsBot => BotIndex >= 0;
    internal bool IsLocal { get; private set; }
    internal bool IsAuthority => health?.IsAuthority ?? true;
    internal int Faction => health.Faction;
    internal BattleInventory Inventory { get; set; }
    internal AttackBehavior Attack => attack;
    internal bool CanUseWeapon => isActiveAndEnabled && !IsDead && !blockPending &&
        !Forced && !(DrivesActions && Replica) && !CurrentBehaviors.BlocksEquipment;
    internal Vector3 InteractionPosition => sync?.InteractionPosition ?? BodyPosition;
    internal Vector3 VisualOffset => sync?.VisualOffset ?? Vector3.zero;
    internal Vector3 AimDirection => view == null || view.AimDirection == Vector3.zero ? transform.forward : view.AimDirection;
    internal float RaisePhase => poseState.Phase;
    internal MotionTarget Motion => output.Motion;
    internal BodyProgress BodyProgress => output.Animation.Progress;
    internal CapsuleDemand Capsule => output.Capsule;
    internal bool Staggered => stateMachine.Current.Upper == stagger;
    internal bool DrivesActions => ActorId == 0 || IsLocal || (IsBot && IsAuthority);
    private bool Replica => sync?.Replica == true;
    private bool Forced => !IsAuthority && sync?.Blocked == true;

    private CharacterObservation observation;
    internal bool RagdollActive => characterPhysics?.RagdollActive == true;
    public Vector3 BodyPosition => characterPhysics?.Position ?? transform.position;
    internal CharacterObservation Observation => RagdollActive
        ? CharacterObservation.AtPelvis(BodyPosition) : observation;
    internal bool IsAttacking => attack != null && attack.IsAttacking;
    internal bool AllowsWeapon => execution?.AllowsWeapon == true;
    public BehaviorSlots CurrentBehaviors => stateMachine?.Current ?? default;
    internal bool UsesAimCamera { get; private set; }
    public bool IsDead => health && health.IsDead;
    public CharacterRigPose RigPose => rigPose;
    public CharacterWeaponMount WeaponMount => rigPose.WeaponMount;

    // 外部调速只修改本实例的原有序列化字段，下轮参数采集时生效。
    public float WalkSpeed { get => walkSpeed; set => walkSpeed = ValidSpeed(value); }
    public float RunSpeed { get => runSpeed; set => runSpeed = ValidSpeed(value); }
    // 运动规则在下一次固定步读取加速度和每秒转向角度。
    public float Acceleration { get => acceleration; set => acceleration = ValidSpeed(value); }
    public float TurnRate { get => turnRate; set => turnRate = ValidSpeed(value); }

    // 反向额外制动只消耗已有速度，不增加新方向的速度上限。
    internal float AccelerationLimit
    {
        get
        {
            float free = Mathf.Max(acceleration, braking);
            return Mathf.Max(free + MoveRules.TurnAllowance(free), Mathf.Max(directionalAcceleration, directionalBraking));
        }
    }
    internal float TurnRateLimit => Mathf.Max(turnRate, directionalTurnRate);
    internal float AimSpeedLimit => Mathf.Max(
        aimMovementSpeeds.TryRead(true, out var walk) ? walk : walkSpeed,
        aimMovementSpeeds.TryRead(false, out var run) ? run : runSpeed);

    // 拒绝非有限值和负数，保留显式停止。
    private static float ValidSpeed(float value) => value > 0f && !float.IsInfinity(value) ? value : 0f;

    // 单独更新瞄准速度，某一档传入空值即可恢复继承基础速度。
    public void SetAimMovementSpeeds(float? walk, float? run) => aimMovementSpeeds.Set(walk, run);

    // 身份在模板激活前确定，未经过战场出生流程的角色保留本机驱动。
    internal void Configure(uint id, int bot, bool local, int faction, bool authority, byte model)
    {
        ActorId = id;
        BotIndex = bot;
        IsLocal = local;
        Model = model;
        health = GetComponent<CharacterHealth>();
        health.Configure(faction, authority);
    }

    // 只在出生和退场时建立或解除绑定，角色不负责创建或销毁同步端。
    internal void BindSync(ICharacterSync driver) => sync = driver;

    // 交接运动时忘掉原控制者的转向记忆，恢复行动前先恢复站立胶囊。
    internal void ResetMovement(bool stand)
    {
        moveRules.Reset();
        if (stand) posture.Apply(CapsuleDemand.Stand);
    }

    // 新控制状态已生效，不再交付由旧输入形成的计划。
    internal void ControlChanged(bool enteredBlock)
    {
        handoff.Invalidate();
        if (enteredBlock) CancelWeaponInput();
    }

    // 远端只接收已获准的局部反应，留到下一轮角色更新消费。
    internal void ReceiveReaction(in ReactionDemand hit)
    {
        if (!IsDead) receivedHit = hit;
    }

    // 装备变化不吞掉下一次选槽。已获准但尚未提交的旧武器操作必须同步退出。
    internal void RevokeWeaponAction()
    {
        controls?.RevokeAction();
        attack?.Interrupt();
        stateMachine?.ReleaseInvalid();
    }

    // 输入源撤销可能发生在行为执行期间或帧末。
    internal void CancelWeaponInput()
    {
        controls?.CancelWeaponInput();
        attack?.Interrupt();
        stateMachine?.ReleaseInvalid();
    }

    // 每个角色的判断器和状态机共用一组行为实例，注册顺序决定申请先后。
    private void Awake()
    {
        GetComponent<CharacterPlanPhase>().Bind(this);
        if (!health) health = GetComponent<CharacterHealth>();
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>(), ragdoll);
        posture = new CharacterPosture(GetComponent<CapsuleCollider>());
        stagger = new StaggerBehavior(health.Stats);
        knockdown = new KnockdownBehavior(health.Stats, injuryTimings, posture.CanStand);
        controls = new CharacterInputControl(inputPipelines);
        movement = new MoveBehavior();
        stateMachine = new BehaviorStateMachine(movement);
        equipment = GetComponent<CharacterEquipment>();
        if (DrivesActions || IsAuthority)
        {
            execution = new CharacterWeaponExecution(this, controls, equipment, health, poseState, sync);
            attack = new AttackBehavior(this, equipment, controls, execution);
            if (DrivesActions)
            {
                view = new CharacterView(transform, inputPipelines, WeaponMount, execution);
                planner = new BehaviorPlanner(movement, knockdown, stagger, attack, new AimBehavior(execution));
            }
            else planner = new BehaviorPlanner(movement, knockdown, stagger, attack);
        }
        if (IsAuthority) health.Changed += InterruptOnInjury;
        sync?.Initialize(characterPhysics, health);
    }

    // 即时撤销尚未提交的射击。冲击在帧末已被取走，到下一帧受击占槽前仍须禁止操作。
    private void InterruptOnInjury()
    {
        if (health.IsDead) { CancelWeaponInput(); return; }
        if (blockPending) return;
        var impact = health.PendingImpact;
        if (!stagger.TriggeredBy(impact) && !knockdown.TriggeredBy(impact)) return;
        blockPending = true;
        if (!CurrentBehaviors.BlocksEquipment) CancelWeaponInput();
    }

    // 强制接管仅替换实际占用的部位，硬直仍保留下身移动。
    private BehaviorPlan ForcedPlan() => sync.FullBody
        ? new BehaviorPlan(knockdown)
        : new BehaviorPlan(new BehaviorRequest(stagger, BehaviorParts.UpperBody), movement.Default, default);

    // 角色只清理自己的生命监听。
    private void OnDestroy()
    {
        if (health) health.Changed -= InterruptOnInjury;
    }

    // 已交接的角色只恢复行为占用，不能重建动画图或再次赋予初速度。
    private void OnEnable()
    {
        if (output.IsDeath)
        {
            stateMachine.ApplyPlan(new BehaviorPlan(death));
            return;
        }
        if (!health.IsDead && DrivesActions) controls.Enable();
        if (modelAnimator && gaitSettings)
            characterAnimation = new CharacterAnimation(modelAnimator, gaitSettings, gaitStartPhase,
                gaitRightContactPhase, runStops, runTurns, rigPose);
        else if (modelAnimator)
            Debug.LogError("模型缺少步态标定资源。", this);
        execution?.Enable(characterAnimation != null);
        if (equipment) equipment.WeaponChanged += RevokeWeaponAction;
        observation = CharacterObservation.Capture(transform, WeaponMount, output.Animation.Progress.FallFraction);
    }

    // 死亡优先于任何普通计划。首次启用或恢复时只按现有状态判断，不重放旧输入。
    private void Update()
    {
        if (characterPhysics.MotorReleased) return;
        var token = handoff.BeginFrame(out var plan);
        try
        {
            if (health.IsDead)
            {
                UpdateDeath(token);
                characterAnimation?.AdvanceDeath(Time.deltaTime); // 在 Animator 求值前交还移动层。
                return;
            }

            // 正常计划必有下身行为，空计划表示尚未完成过上一轮判断。
            if (Forced) plan = ForcedPlan();
            else if (plan.Target.Lower == null)
                plan = planner != null ? DecidePlan(default) : new BehaviorPlan(default, movement.Default, default);
            if (token.IsRunning) UpdateActive(token, plan);
        }
        catch
        {
            handoff.Invalidate();
            throw;
        }
    }

    // 先交付上轮计划，再采集连续输入。同步停用后不能覆盖已经清理的状态。
    private void UpdateActive(FrameToken token, in BehaviorPlan plan)
    {
        stateMachine.ApplyPlan(plan);
        if (!token.IsRunning) return;
        if (stateMachine.Current.Upper is InjuryBehavior) blockPending = false;
        var reaction = IsAuthority ? DeliverImpact(plan) : receivedHit;
        receivedHit = null;
        // 采集会重置上一轮撤销标记，先丢弃已撤销的选槽输入。
        var selection = controls.AllowsWeapon ? plan.Selection : null;
        controls.Collect(characterPhysics.Forward, token, !CanUseWeapon);
        if (!token.IsRunning) return;
        if (selection.HasValue && AllowsWeapon && equipment && equipment.isActiveAndEnabled)
        {
            if (Inventory != null) Inventory.TrySelectWeapon(selection.Value);
            else if (equipment.Role && equipment.Role.isActiveAndEnabled)
                equipment.Role.TrySelectWeapon(selection.Value, out _);
        }
        if (!token.IsRunning) return;
        // 选槽通过既有帧末规划交付。按下当帧先撤销旧攻击，不能把待发或按住的扳机带给新枪。
        if (controls.Active && equipment && equipment.Role)
        {
            var role = equipment.Role;
            var requested = controls.Frame.Selection;
            if (controls.AllowsWeapon && requested.HasValue &&
                requested.Value != (role.PendingSelection ?? role.SelectedWeaponSlot)) RevokeWeaponAction();
            if (!equipment.isActiveAndEnabled || equipment.CurrentWeapon == null || role.SelectionPending)
                controls.WaitForRelease();
        }

        var frame = new BehaviorFrame(controls.Frame, walkSpeed, runSpeed, aimMovementSpeeds);
        var result = !IsAuthority && sync?.FullBody == true ? sync.ReplicatedBody() : stateMachine.Update(frame);
        if (!token.IsRunning) return;
        posture.Apply(result.Capsule);

        output = result;
        if (IsAuthority) sync?.AfterActions(reaction);
        if (!token.IsRunning) return;
        UsesAimCamera = output.UsesAimCamera;
        Present(controls.TakePoseInterrupt() || stateMachine.InterruptedPose, reaction);
        if (!token.IsRunning) return;
        if (DrivesActions) view.Refresh(UsesAimCamera, characterAnimation?.Presented == true, token);
        else if (WeaponMount && WeaponMount.NeedsAimPoint)
            WeaponMount.SetAimPoint(BodyPosition + Vector3.up * 1.5f + (sync?.ObservedAim ?? transform.forward) * 50f);
    }

    // 轻伤不占槽位。硬直必须实际获准才给出重反应，击倒期间忽略新的局部冲击。
    private ReactionDemand? DeliverImpact(in BehaviorPlan plan)
    {
        var upper = stateMachine.Current.Upper;
        if (upper == knockdown)
        {
            if (plan.Restart == BehaviorParts.FullBody) stagger.Clear();
            return null;
        }
        ref readonly var impact = ref plan.Impact;
        if (impact.Damage <= 0f || knockdown.TriggeredBy(impact)) return null;
        bool heavy = stagger.TriggeredBy(impact);
        if (heavy && upper != stagger) return null;
        return new ReactionDemand(impact, heavy);
    }

    // 首次死亡仍通过状态机退出原行为。仅把上一轮姿态交给表现层一次。
    private void UpdateDeath(FrameToken token)
    {
        if (output.IsDeath) return;
        var previous = output.Animation.Progress.Stage;
        controls.Stop();
        UsesAimCamera = false;
        stateMachine.ApplyPlan(new BehaviorPlan(death));
        if (!token.IsRunning) return;
        output = stateMachine.Update(default);
        poseState.Reset();
        if (equipment) equipment.WeaponChanged -= RevokeWeaponAction;
        execution?.Disable();
        // 释放手持显示和订阅，库存数据仍由原角色持有。
        if (equipment) equipment.enabled = false;
        if (!token.IsRunning) return;
        bool groundedIntro = characterPhysics.Supported && sync?.AllowsDeathIntro != false;
        characterAnimation?.BeginDeath(health.DeathDirection, previous, groundedIntro,
            characterPhysics.Velocity, poseFadeTime);
    }

    // 逻辑姿态在没有模型时仍推进，表现层按同一份结果选取动作。
    private void Present(bool interrupt, ReactionDemand? reaction)
    {
        var target = output.Motion;
        MotionSnapshot motion = default;
        if (Replica)
        {
            motion = sync.Sample(out var goal);
            if (!sync.FullBody) target = goal;
        }
        else if (characterAnimation != null) motion = characterPhysics.ReadMotion();
        if (DrivesActions) poseState.Advance(output.Animation.Upper, interrupt, Time.deltaTime);
        else poseState.Observe(sync == null || sync.Blocked ? 0f : sync.ObservedPhase, interrupt);
        if (characterAnimation == null) return;
        float distance = target.Velocity == Vector3.zero
            ? MoveRules.StoppingDistance(motion.SurfaceSpeed, braking, Time.fixedDeltaTime) : 0f;
        var frame = new AnimationFrame(motion, target, distance, Time.deltaTime, poseFadeTime);
        characterAnimation.Apply(output.Animation.Progress, frame, poseState, reaction, transform.position,
            controls.Frame.HasLocalControl);
    }

    // 在模型求值后提交本轮操作，其他角色此时仍可能产生影响本角色的事件。
    private void LateUpdate()
    {
        var token = handoff.CurrentFrame;
        if (!token.IsRunning) return;
        if (output.IsDeath)
        {
            handoff.Invalidate();
            bool release = characterAnimation == null || characterAnimation.CanReleaseBones(characterPhysics.Supported);
            characterPhysics.SamplePose(release);
            if (release)
            {
                CharacterAnimation.ReleaseBones(modelAnimator);
                characterAnimation = null;
                characterPhysics.ReleaseMotor();
            }
            return;
        }

        characterPhysics.SamplePose(false);
        if (health.IsDead)
        {
            handoff.Invalidate();
            return;
        }
        observation = CharacterObservation.Capture(transform, WeaponMount, output.Animation.Progress.FallFraction);
        if (DrivesActions && CanUseWeapon) attack.CommitLocal(token);
        handoff.MarkSubmitted(token);
    }

    // 各角色提交后统一判断一次。已死亡角色由下次更新直接接管。
    internal void FinishFrame()
    {
        if (planner == null || !handoff.NeedsPlan || health.IsDead || Forced) return;
        handoff.Finish(DecidePlan(controls.Frame));
    }

    // 正常帧和恢复帧都只取一次受击，未获准的反应不留到下一轮。
    private BehaviorPlan DecidePlan(in CharacterInputFrame input) =>
        planner.Decide(stateMachine.Current, new BehaviorInput(input, health.TakeImpact()));

    // 主动死亡立即生效，最迟在下一次行为交接时接管身体。
    public void Die()
    {
        if (!health) health = GetComponent<CharacterHealth>();
        health.Die(Vector3.back);
    }

    // 每个固定步重新读取支撑和实速，沿用最近一次提交的目标，不消费帧末计划。
    private void FixedUpdate()
    {
        // 生命结算可能晚于上次 Update。停止主动驱动和坡面补偿，保留引擎重力及碰撞。
        if (health.IsDead || Replica) return;
        var step = characterPhysics.PrepareStep(Time.fixedDeltaTime, groundSupport, externalDeceleration);
        // 默认零目标同时覆盖首次行为交接前和击倒期间的地面制动。
        bool directional = output.Motion.Mode == MovementMode.Directional;
        var change = moveRules.Calculate(step, output.Motion,
            directional ? directionalAcceleration : acceleration,
            directional ? directionalBraking : braking,
            directional ? directionalTurnRate : turnRate);
        characterPhysics.ApplyStep(step, change);
    }

    // 登记新接触，供下一物理步预测刚体运动。
    private void OnCollisionEnter(Collision collision)
    {
        if (isActiveAndEnabled && !Replica)
            characterPhysics.UpdateContacts(collision);
    }

    // 用求解后的接触点更新角色当前接触的表面。
    private void OnCollisionStay(Collision collision)
    {
        if (isActiveAndEnabled && !Replica)
            characterPhysics.UpdateContacts(collision);
    }

    // 在角色离开表面时移除该碰撞体的约束。
    private void OnCollisionExit(Collision collision) => characterPhysics?.RemoveContacts(collision.collider);

    // 撤销普通计划和运动目标，保留停用前的身体进度供死亡接管。
    private void OnDisable()
    {
        handoff.Invalidate();
        blockPending = false;
        receivedHit = null;
        controls?.Stop();
        if (equipment) equipment.WeaponChanged -= RevokeWeaponAction;
        execution?.Disable();
        attack?.Interrupt();
        stateMachine?.Stop();
        UsesAimCamera = false;
        if (!output.IsDeath) output = new BehaviorOutput(output.Animation);
        poseState.Reset();
        moveRules.Reset();
        characterPhysics?.ResetMotion();
        if (!output.IsDeath) characterAnimation?.Reset();
        characterAnimation = null;
    }
}
