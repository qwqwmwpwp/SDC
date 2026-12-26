using System.Collections.Generic;
using UnityEngine;

// 独立驱动本角色的伤情、行为、刚体和表现，帧末提交依赖模型姿态的操作。
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(CharacterHealth), typeof(CharacterPlanPhase))]
[DefaultExecutionOrder(-5)]
public class Player : MonoBehaviour
{
    [SerializeField] private CharacterAnimationSet gaitSettings;
    private ActorModel modelRig;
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
    private CharacterInputControl controls;
    private MoveBehavior movement;
    private CharacterEquipment equipment;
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
    internal IReadOnlyList<Player> BattleActors { get; set; }
    internal BattleActor Record { get; private set; }
    internal uint ActorId => Record?.Id ?? 0;
    internal byte Model => Record?.Model ?? 0;
    internal bool IsBot => Record?.BotIndex >= 0;
    internal bool IsLocal { get; private set; }
    internal bool DrivesActions { get; private set; } = true;
    internal bool SupportsPatrol => inputPipelines.Length == 1 &&
        inputPipelines[0] is EnemyInputPipeline;
    private EnemyInputPipeline patrol;
    private Vector3? patrolDirection;
    internal CharacterAnimationSet GaitSettings => gaitSettings;
    internal bool IsAuthority => health?.IsAuthority ?? true;
    internal int Faction => health.Faction;
    internal BattleInventory Inventory { get; set; }
    internal ILocalShotSink LocalShots { get; set; }
    // 战场可以在角色激活前装配输入，独立放置的角色由 Awake 首次取得同一入口。
    internal CharacterInputControl Input => controls ??= new CharacterInputControl(this, inputPipelines);
    internal CharacterCombat Combat { get; private set; }
    internal bool CanUseWeapon => isActiveAndEnabled && !IsDead && !blockPending &&
        !Forced && !(DrivesActions && Replica) && !CurrentBehaviors.BlocksEquipment;
    internal Vector3 InteractionPosition => sync?.InteractionPosition ?? transform.position;
    internal Vector3 VisualOffset => sync?.VisualOffset ?? Vector3.zero;
    internal Vector3 AimDirection => view == null || view.AimDirection == Vector3.zero ? transform.forward : view.AimDirection;
    internal float RaisePhase => poseState.Phase;
    internal MotionTarget Motion => output.Motion;
    internal BodyProgress BodyProgress => output.Animation.Progress;
    internal bool Staggered => stateMachine.Current.Upper == stagger;
    private bool Replica => sync?.Replica == true;
    private ref ControlState Control => ref Record.Life.Control;
    private bool Forced => !IsAuthority && sync != null && Control.Blocked;
    private double stageReceived;
    private bool skipDeathIntro;

    private CharacterObservation observation;
    internal bool RagdollActive => modelRig && modelRig.Released;
    public Vector3 BodyPosition => RagdollActive ? modelRig.Pelvis : transform.position;
    internal CharacterObservation Observation => observation;
    public BehaviorSlots CurrentBehaviors => stateMachine?.Current ?? default;
    internal bool UsesAimCamera { get; private set; }
    public bool IsDead => health && health.IsDead;
    internal ActorModel ModelRig => modelRig;
    internal bool ModelReady => IsDead || characterAnimation?.Presented == true;
    internal Pose? DisplayPose => sync?.DisplayPose;
    public CharacterWeaponMount WeaponMount => modelRig ? modelRig.Mount : null;
    public CharacterAppearance Appearance => modelRig ? modelRig.Appearance : null;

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

    // 操作者和结算权限分开指定。房主只有一份运动实例，网络副本没有输入权限。
    internal void Configure(BattleActor record, bool local, bool ai)
    {
        Record = record;
        IsLocal = local;
        DrivesActions = local || ai;
        health = GetComponent<CharacterHealth>();
        health.Configure(record);
        if (!ai) return;
        walkSpeed = record.WalkSpeed;
        if (SupportsPatrol) patrol = (EnemyInputPipeline)inputPipelines[0];
    }

    // 路点和速度先于首个固定步恢复。接管中的击倒和未完成的武器动作始终保留实例。
    internal void ResumePatrol()
    {
        if (!patrol || IsDead) return;
        patrol.Waypoint = Record.Waypoint;
        if (Record.Velocity != Vector3.zero)
            characterPhysics.SetReplica(false, Record.Position, Record.Yaw, Record.Velocity, 0f, true);
    }

    private bool IdlePatrol => patrol && patrol.isActiveAndEnabled && patrol.Patrolling &&
        Input.SourceAt(0) == patrol && Input.SourceVersion == 0 && !handoff.HasPendingAction &&
        CurrentBehaviors.Upper == null && health.PendingImpact.Damage <= 0f && RaisePhase <= 0f &&
        !Combat.Status.Reloading && !Combat.Status.IsAttacking;

    internal bool CanSuspend => Inventory.CanSuspend && (IsDead ? output.IsDeath :
        IdlePatrol && characterPhysics.Supported && !blockPending);

    internal void SetPatrolRate(bool simplified, float elapsed)
    {
        patrolDirection = simplified && IdlePatrol ? patrol.PatrolStep(elapsed) : null;
    }

    internal void PublishState()
    {
        if (!isActiveAndEnabled || !IsAuthority) return;
        Record.Position = Replica || IsDead ? InteractionPosition : characterPhysics.MotorPosition;
        Record.Yaw = characterPhysics.MotorYaw;
        if (!Replica) Record.Velocity = IsDead ? default : characterPhysics.Velocity;
        if (!patrol) return;
        Record.Waypoint = patrol.Waypoint;
        Record.WalkSpeed = walkSpeed;
    }

    // 只在出生和退场时建立或解除绑定，角色不负责创建或销毁同步端。
    internal void BindSync(ICharacterSync driver) => sync = driver;

    // 交接运动时忘掉原控制者的转向记忆，恢复行动前先恢复站立胶囊。
    internal void ResetMovement(bool stand)
    {
        moveRules.Reset();
        if (modelRig) modelRig.ResetSampling();
        if (stand) posture.Apply(CapsuleDemand.Stand);
    }

    // 首次看到尸体不补播起势。击倒和致死同批到达时，以主机记录的阶段为准。
    internal void ReceiveControl(in ControlState next, bool initial = false)
    {
        bool enteredBlock = !Control.Blocked && next.Blocked;
        Control = next;
        stageReceived = Time.timeAsDouble;
        skipDeathIntro = next.Dead && (initial || next.Stage != BodyStage.Standing);
        if (initial) return;
        handoff.Invalidate();
        if (enteredBlock) CancelWeaponInput();
    }

    // 远端只接收已获准的局部反应，留到下一轮角色更新消费。
    internal void ReceiveReaction(in ReactionDemand hit)
    {
        if (!IsDead) receivedHit = hit;
    }

    // 输入源撤销可能发生在行为执行期间或帧末。
    internal void CancelWeaponInput() => Combat?.CancelWeaponInput();

    // 每个角色的判断器和状态机共用一组行为实例，注册顺序决定申请先后。
    private void Awake()
    {
        GetComponent<CharacterPlanPhase>().Bind(this);
        if (!health) health = GetComponent<CharacterHealth>();
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>());
        posture = new CharacterPosture(GetComponent<CapsuleCollider>());
        stagger = new StaggerBehavior(health.Stats);
        knockdown = new KnockdownBehavior(health.Stats, gaitSettings ? gaitSettings.InjuryTimings : null, posture.CanStand);
        var input = Input;
        movement = new MoveBehavior();
        stateMachine = new BehaviorStateMachine(movement);
        equipment = GetComponent<CharacterEquipment>();
        if (DrivesActions || IsAuthority)
        {
            if (DrivesActions) view = new CharacterView(this, input);
            Combat = new CharacterCombat(this, equipment, input, stateMachine, health, poseState, sync, view);
            planner = DrivesActions
                ? new BehaviorPlanner(movement, knockdown, stagger, Combat.Attack, Combat.CreateAim())
                : new BehaviorPlanner(movement, knockdown, stagger, Combat.Attack);
        }
        sync?.Initialize(characterPhysics, health);
        // 先让同步端封存致死前的运动，再统一撤销碰撞，死亡起势完全由表现推进。
        health.Changed += InterruptOnInjury;
        if (health.IsDead) characterPhysics.ReleaseMotor();
    }

    // 即时撤销尚未提交的射击。冲击在帧末已被取走，到下一帧受击占槽前仍须禁止操作。
    private void InterruptOnInjury()
    {
        if (health.IsDead)
        {
            characterPhysics.ReleaseMotor();
            CancelWeaponInput();
            return;
        }
        if (!IsAuthority || blockPending || health.PendingImpact.Control == InjuryControl.None) return;
        blockPending = true;
        if (!CurrentBehaviors.BlocksEquipment) CancelWeaponInput();
    }

    // 强制接管仅替换实际占用的部位，硬直仍保留下身移动。
    private BehaviorPlan ForcedPlan() => Control.Full
        ? new BehaviorPlan(knockdown)
        : new BehaviorPlan(new BehaviorRequest(stagger, BehaviorParts.UpperBody), movement.Default, default);

    // 全身接管期间只推进行为进度，阶段切换仍等战场确认。
    private BehaviorOutput ReplicatedBody()
    {
        ref readonly var state = ref Control;
        float elapsed = state.Elapsed + (float)(Time.timeAsDouble - stageReceived);
        var progress = new BodyProgress(state.Stage, state.FaceDown, state.Sequence, elapsed, state.Duration);
        return new BehaviorOutput(new AnimationDemand(progress: progress), capsule:
            state.Low ? CapsuleDemand.Lower : CapsuleDemand.Stand);
    }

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
        if (modelRig) characterAnimation = modelRig.Animate();
        Combat?.Enable();
        observation = CharacterObservation.Capture(InteractionPosition, output.Animation.Progress.FallFraction);
    }

    // 本人在首次激活前装配，其他人可随时重挂。先绑定跨树引用，再由 RigBuilder 建动画图。
    internal void AttachModel(ActorModel source, Transform staging)
    {
        if (modelRig || !source) return;
        var instance = Instantiate(source, staging, false);
        instance.gameObject.SetActive(false);
        instance.transform.SetParent(transform, false);
        instance.Bind(health, GetComponent<CapsuleCollider>());
        modelRig = instance;
        instance.gameObject.SetActive(true);
        if (IsDead)
        {
            instance.ShowCorpse(health.DeathDirection.z > 0f);
            return;
        }
        if (!equipment) equipment = GetComponent<CharacterEquipment>();
        equipment.BindMount(instance.Mount);
        if (isActiveAndEnabled) characterAnimation = instance.Animate();
    }

    internal void DetachModel()
    {
        if (IsLocal || !modelRig) return;
        equipment.BindMount(null);
        characterAnimation?.Reset();
        characterAnimation = null;
        modelRig.gameObject.SetActive(false);
        Destroy(modelRig.gameObject);
        modelRig = null;
    }

    // 死亡优先于任何普通计划。首次启用或恢复时只按现有状态判断，不重放旧输入。
    private void Update()
    {
        if (output.IsDeath && characterAnimation == null) return;
        var token = handoff.BeginFrame(out var plan);
        try
        {
            if (health.IsDead)
            {
                UpdateDeath(token);
                characterAnimation?.AdvanceDeath(Time.deltaTime); // 在 Animator 求值前交还移动层。
                return;
            }

            // 路线决策由战场降频，实际运动和本地动画仍按各自的时序推进。
            if (patrolDirection.HasValue && IdlePatrol && plan.Impact.Damage <= 0f &&
                !plan.Selection.HasValue && plan.Target.Upper == null)
            {
                var input = new CharacterInputFrame { WantsWalk = true, MoveDirection = patrolDirection.Value };
                output = movement.Update(new BehaviorFrame(input, walkSpeed, runSpeed, aimMovementSpeeds));
                if (characterAnimation != null) AdvancePose(controls.TakePoseInterrupt(), null);
                return;
            }
            patrolDirection = null;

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
        Combat?.ApplySelection(selection, token);
        if (!token.IsRunning) return;

        var frame = new BehaviorFrame(controls.Frame, walkSpeed, runSpeed, aimMovementSpeeds);
        var result = !IsAuthority && sync != null && Control.Full ? ReplicatedBody() : stateMachine.Update(frame);
        if (!token.IsRunning) return;
        posture.Apply(result.Capsule);

        output = result;
        if (IsAuthority && Record != null)
        {
            var previous = Control;
            Control.Commit(BodyProgress, output.Capsule, Staggered);
            sync?.AfterActions(reaction, previous);
        }
        if (!token.IsRunning) return;
        UsesAimCamera = output.UsesAimCamera;
        AdvancePose(controls.TakePoseInterrupt() || stateMachine.InterruptedPose, reaction);
        if (!token.IsRunning) return;
        if (DrivesActions) view.Refresh(UsesAimCamera, Combat.PrepareSight(characterAnimation?.Presented == true), token);
        else if (WeaponMount && WeaponMount.NeedsAimPoint)
            WeaponMount.SetAimPoint(BodyPosition + Vector3.up * 1.5f + (sync?.ObservedAim ?? transform.forward) * 50f);
    }

    // 击倒期间忽略局部冲击。其他命中按实际伤害给出反应，无需先取得上身槽位。
    private ReactionDemand? DeliverImpact(in BehaviorPlan plan)
    {
        if (stateMachine.Current.Upper == knockdown)
        {
            if (plan.Restart == BehaviorParts.FullBody) stagger.Clear();
            return null;
        }
        ref readonly var impact = ref plan.Impact;
        if (impact.Damage <= 0f || impact.Control == InjuryControl.Knockdown) return null;
        return new ReactionDemand(impact);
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
        Combat?.Disable();
        // 释放手持显示和订阅，库存数据仍由原角色持有。
        if (equipment) equipment.enabled = false;
        if (!token.IsRunning) return;
        bool groundedIntro = characterPhysics.WasSupported && !skipDeathIntro;
        characterAnimation?.BeginDeath(health.DeathDirection, previous, groundedIntro,
            characterPhysics.FinalVelocity, poseFadeTime);
    }

    // 运动副本和举枪时钟始终推进，只有最后的动画提交依赖本地模型。
    private void AdvancePose(bool interrupt, ReactionDemand? reaction)
    {
        var target = output.Motion;
        MotionSnapshot motion = default;
        if (Replica)
        {
            motion = sync.Sample(out var goal);
            if (!Control.Full) target = goal;
        }
        else if (characterAnimation != null) motion = characterPhysics.ReadMotion();
        if (DrivesActions) poseState.Advance(output.Animation.Upper, interrupt, Time.deltaTime);
        else poseState.Observe(sync == null || Control.Blocked ? 0f : sync.ObservedPhase, interrupt);
        if (characterAnimation == null) return;
        if (!IsLocal) modelRig.Place(DisplayPose);
        float distance = target.Velocity == Vector3.zero
            ? MoveRules.StoppingDistance(motion.SurfaceSpeed, braking, Time.fixedDeltaTime) : 0f;
        var frame = new AnimationFrame(motion, target, distance, Time.deltaTime, poseFadeTime);
        characterAnimation.Apply(output.Animation.Progress, frame, poseState, reaction);
    }

    // 在模型求值后提交本轮操作，其他角色此时仍可能产生影响本角色的事件。
    private void LateUpdate()
    {
        var token = handoff.CurrentFrame;
        if (!token.IsRunning) return;
        if (output.IsDeath)
        {
            handoff.Invalidate();
            if (characterAnimation == null) return;
            if (characterAnimation.CanReleaseBones(characterPhysics.WasSupported))
            {
                modelRig.ReleaseBones(characterPhysics.FinalVelocity);
                characterAnimation = null;
            }
            else modelRig.SamplePose();
            return;
        }

        if (modelRig) modelRig.SamplePose();
        if (health.IsDead)
        {
            handoff.Invalidate();
            return;
        }
        observation = CharacterObservation.Capture(InteractionPosition, output.Animation.Progress.FallFraction);
        if (patrolDirection.HasValue)
        {
            handoff.Invalidate();
            return;
        }
        Combat?.CommitLocal(token);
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
        patrolDirection = null;
        controls?.Stop();
        Combat?.Disable();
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
