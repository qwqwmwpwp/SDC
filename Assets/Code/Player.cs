using UnityEngine;

// 独立驱动本角色的伤情、行为、刚体和表现，帧末提交依赖模型姿态的操作。
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(CharacterHealth), typeof(CharacterPlanPhase))]
[DefaultExecutionOrder(-5)]
public partial class Player : MonoBehaviour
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

    // 拒绝非有限值和负数，保留显式停止。
    private static float ValidSpeed(float value) => value > 0f && !float.IsInfinity(value) ? value : 0f;

    // 单独更新瞄准速度，某一档传入空值即可恢复继承基础速度。
    public void SetAimMovementSpeeds(float? walk, float? run) => aimMovementSpeeds.Set(walk, run);

    // 换装和输入源撤销都可能发生在行为执行期间或帧末。
    internal void CancelWeaponInput()
    {
        controls?.CancelWeaponInput();
        stateMachine?.ReleaseInvalid();
    }

    // 每个角色的判断器和状态机共用一组行为实例，注册顺序决定申请先后。
    private void Awake()
    {
        GetComponent<CharacterPlanPhase>().Bind(this);
        health = GetComponent<CharacterHealth>();
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>(), ragdoll);
        posture = new CharacterPosture(GetComponent<CapsuleCollider>());
        stagger = new StaggerBehavior(health.Stats);
        knockdown = new KnockdownBehavior(health.Stats, injuryTimings, posture.CanStand);
        controls = new CharacterInputControl(inputPipelines);
        movement = new MoveBehavior();
        stateMachine = new BehaviorStateMachine(movement);
        equipment = GetComponent<CharacterEquipment>();
        if (DrivesActions)
        {
            execution = new CharacterWeaponExecution(controls, stateMachine, equipment, health, WeaponMount, poseState);
            view = new CharacterView(transform, inputPipelines, WeaponMount, execution);
            attack = new AttackBehavior(equipment, controls, execution);
            planner = new BehaviorPlanner(movement, knockdown, stagger, attack, new AimBehavior(execution));
        }
        else if (MatchSession.IsServer)
            planner = new BehaviorPlanner(movement, knockdown, stagger);
        PrepareNetwork();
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
        if (equipment) equipment.WeaponChanged += CancelWeaponInput;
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
            if (!MatchSession.IsServer && control.Blocked) plan = ForcedPlan();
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
        var reaction = MatchSession.IsServer ? DeliverImpact(plan) : receivedHit;
        receivedHit = null;
        if (reaction.HasValue && MatchSession.IsOnline && MatchSession.IsServer)
            ActorMessages.React(NetId, reaction.Value);
        // 采集会重置上一轮撤销标记，先丢弃已撤销的选槽输入。
        var selection = controls.AllowsWeapon ? plan.Selection : null;
        controls.Collect(characterPhysics.Forward, token);
        if (!token.IsRunning) return;
        if (selection.HasValue && AllowsWeapon && CanUseWeapon && equipment && !MatchSession.MenuOpen)
            equipment.TrySelectWeapon(selection.Value, out _);
        // 选槽事务可能同步停用角色。空手时按住的输入不能传给后续装备。
        if (!token.IsRunning) return;
        if (controls.Active && (!equipment || !equipment.isActiveAndEnabled || equipment.CurrentWeapon == null))
            controls.WaitForRelease();

        var frame = new BehaviorFrame(controls.Frame, walkSpeed, runSpeed, aimMovementSpeeds);
        var result = !MatchSession.IsServer && control.Full ? ReplicatedBody() : stateMachine.Update(frame);
        if (!token.IsRunning) return;
        posture.Apply(result.Capsule);

        output = result;
        if (MatchSession.IsServer && sync != null) PublishControl();
        UsesAimCamera = output.UsesAimCamera;
        Present(controls.TakePoseInterrupt() || stateMachine.InterruptedPose, reaction);
        if (!token.IsRunning) return;
        if (DrivesActions) view.Refresh(UsesAimCamera, characterAnimation?.Presented == true, token);
        else if (WeaponMount && WeaponMount.NeedsAimPoint)
            WeaponMount.SetAimPoint(BodyPosition + Vector3.up * 1.5f + observed.Aim * 50f);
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
        if (equipment) equipment.WeaponChanged -= CancelWeaponInput;
        execution?.Disable();
        // 释放手持显示和订阅，库存数据仍由原角色持有。
        if (equipment) equipment.enabled = false;
        if (!token.IsRunning) return;
        characterAnimation?.BeginDeath(health.DeathDirection, previous, characterPhysics.Supported,
            characterPhysics.Velocity, poseFadeTime);
    }

    // 逻辑姿态在没有模型时仍推进，表现层按同一份结果选取动作。
    private void Present(bool interrupt, ReactionDemand? reaction)
    {
        if (Replica) observed = sync.Sample();
        if (DrivesActions) poseState.Advance(output.Animation.Upper, interrupt, Time.deltaTime);
        else poseState.Observe(control.Blocked ? 0f : observed.Phase, interrupt);
        if (characterAnimation == null) return;
        var motion = Replica ? observed.Observed : characterPhysics.ReadMotion();
        var target = Replica && !control.Full ? observed.Goal : output.Motion;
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
            bool release = !PendingHandoff && (characterAnimation == null || characterAnimation.CanReleaseBones(characterPhysics.Supported));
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
        if (DrivesActions && CanUseWeapon) execution.Commit(token);
        handoff.MarkSubmitted(token);
    }

    // 各角色提交后统一判断一次。已死亡角色由下次更新直接接管。
    internal void FinishFrame()
    {
        if (planner == null || !handoff.NeedsPlan || health.IsDead || (!MatchSession.IsServer && control.Blocked)) return;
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
        controls?.Stop();
        if (equipment) equipment.WeaponChanged -= CancelWeaponInput;
        execution?.Disable();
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
