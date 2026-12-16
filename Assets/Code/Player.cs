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
    [SerializeField, HideInInspector] private float[] gaitDurations; // 按控制器状态顺序派生的片段时长（秒）。
    [SerializeField, HideInInspector] private float gaitStartPhase; // 参考步态的左脚接地相位。
    [SerializeField, HideInInspector] private float gaitRightContactPhase;
    [SerializeField, HideInInspector] private RunStopTiming[] runStops; // 按左右制动脚从控制器派生。
    [SerializeField, HideInInspector] private RunTurnTiming[] runTurns;
    [SerializeField, HideInInspector] private InjuryMotionTiming[] injuryTimings;
    [SerializeField] private CharacterRigPose rigPose = new CharacterRigPose();
    [SerializeField] private CharacterInputPipeline[] inputPipelines = System.Array.Empty<CharacterInputPipeline>();
    [SerializeField, Min(0f)] private float walkSpeed = 2f;
    [SerializeField, Min(0f)] private float runSpeed = 5f;
    [SerializeField] private AimMovementSpeeds aimMovementSpeeds = new AimMovementSpeeds();
    [SerializeField, Min(0f)] private float acceleration = 18f;
    [SerializeField, Min(0f), Tooltip("移动减速度（米/秒²）。在可站稳的地面松手时作用于刚体实际沿面速度。")]
    private float resistance = 6f;
    [SerializeField, Min(0f), Tooltip("脚下支撑能够抵消的沿坡重力加速度（米/秒²）。")]
    private float groundSupport = 6f;
    [SerializeField, Min(0f)] private float turnRate = 360f;
    [SerializeField, Min(0f)] private float poseFadeTime = 0.12f;
    [SerializeField, Min(0f), Tooltip("从直行混入单侧完整转向姿态的秒数，0 表示立即切换。")]
    private float turnBlendTime = 0.12f;

    private readonly CharacterPlanHandoff handoff = new CharacterPlanHandoff();
    private BehaviorPlanner planner;
    private BehaviorStateMachine stateMachine;
    private AttackBehavior attack;
    private CharacterInputControl controls;
    private CharacterWeaponActions actions;
    private CharacterHealth health;
    private CharacterPhysics characterPhysics;
    private CharacterPosture posture;
    private CharacterAnimation characterAnimation;
    private StaggerBehavior stagger;
    private KnockdownBehavior knockdown;
    private DeathBehavior death;
    private CharacterView view;
    private readonly CharacterPoseState poseState = new CharacterPoseState();
    private readonly MoveRules moveRules = new MoveRules();
    private BehaviorOutput output; // 最后一次执行完成的结果，运动规则和目标一起交给固定步。
    private bool dormant;

    internal CharacterObservation Observation { get; private set; }
    internal bool IsAttacking => attack != null && attack.IsAttacking;
    internal bool AllowsWeapon => actions?.AllowsWeapon == true;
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

    // 输入源只撤销操作，不对外暴露角色内部的采集与启停接口。
    internal void CancelWeaponInput() => controls?.CancelWeaponInput();

    // 每个角色的判断器和状态机共用一组行为实例，注册顺序决定申请先后。
    private void Awake()
    {
        GetComponent<CharacterPlanPhase>().Bind(this);
        health = GetComponent<CharacterHealth>();
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>());
        posture = new CharacterPosture(GetComponent<CapsuleCollider>());
        stagger = new StaggerBehavior(health.Stats);
        knockdown = new KnockdownBehavior(health.Stats, injuryTimings, moveRules.Brake, posture.CanStand);
        controls = new CharacterInputControl(inputPipelines);
        var movement = new MoveBehavior(moveRules.Drive);
        stateMachine = new BehaviorStateMachine(movement);
        actions = new CharacterWeaponActions(controls, stateMachine, GetComponent<CharacterEquipment>(),
            health, WeaponMount, poseState);
        view = new CharacterView(transform, inputPipelines, WeaponMount, actions);
        attack = new AttackBehavior(actions);
        planner = new BehaviorPlanner(movement, knockdown, stagger, attack, new AimBehavior(actions));
    }

    // 重新绑定表现并发布初始观察点，死亡角色只恢复动作和末姿。
    private void OnEnable()
    {
        dormant = false;
        if (!health.IsDead) controls.Enable();
        if (modelAnimator && gaitSettings)
            characterAnimation = new CharacterAnimation(modelAnimator, gaitSettings, gaitDurations, gaitStartPhase,
                gaitRightContactPhase, runStops, runTurns, rigPose);
        else if (modelAnimator)
            Debug.LogError("模型缺少步态标定资源。", this);
        actions.Enable(characterAnimation != null);
        Observation = CharacterObservation.Capture(transform, WeaponMount, output.Animation.Progress.FallFraction);
    }

    // 死亡优先于任何普通计划。首次启用或恢复时只按现有状态判断，不重放旧输入。
    private void Update()
    {
        if (dormant) return;
        var token = handoff.BeginFrame(out var plan);
        try
        {
            if (health.IsDead)
            {
                UpdateDeath(token);
                return;
            }

            // 正常计划必有下身行为，空计划表示尚未完成过上一轮判断。
            if (plan.Target.Lower == null) plan = DecidePlan(default);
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
        var reaction = DeliverImpact(plan);
        var equipment = actions.Prepare(plan.Equipment, stateMachine.Current);
        controls.Collect(characterPhysics.Forward, token);
        if (!token.IsRunning) return;
        actions.ApplySelection(equipment, token);
        if (!token.IsRunning) return;

        var frame = new BehaviorFrame(controls.Frame, walkSpeed, runSpeed, aimMovementSpeeds);
        var result = stateMachine.Update(frame);
        if (!token.IsRunning) return;
        posture.Apply(result.Capsule);
        actions.Apply(equipment);
        if (!token.IsRunning) return;

        output = result;
        UsesAimCamera = output.UsesAimCamera;
        Present(controls.TakePoseInterrupt() || stateMachine.InterruptedPose, reaction);
        if (token.IsRunning) view.Refresh(UsesAimCamera, characterAnimation?.Presented == true, token);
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

    // 接管仍由状态机退出旧行为。停用恢复时复用同一个死亡动作和时钟。
    private void UpdateDeath(FrameToken token)
    {
        bool entering = stateMachine.Current.Upper is not DeathBehavior;
        if (entering)
        {
            death ??= new DeathBehavior(injuryTimings, moveRules.Brake, health.DeathDirection, output.Animation.Progress);
            controls.Stop();
            UsesAimCamera = false;
            stateMachine.ApplyPlan(new BehaviorPlan(death));
            if (!token.IsRunning) return;
        }
        output = stateMachine.Update(default);
        posture.Apply(output.Capsule);
        Present(entering, null);
    }

    // 逻辑姿态在没有模型时仍推进，表现层按同一份结果选取动作。
    private void Present(bool interrupt, ReactionDemand? reaction)
    {
        poseState.Advance(output.Animation.Upper, interrupt, Time.deltaTime);
        if (characterAnimation == null) return;
        var frame = new AnimationFrame(characterPhysics.ReadMotion(), output.Motion.Velocity,
            characterPhysics.Forward, Time.deltaTime, poseFadeTime, turnBlendTime, resistance);
        characterAnimation.Apply(output.Animation, frame, poseState, reaction, transform.position,
            controls.Frame.HasLocalControl);
    }

    // 在模型求值后提交本轮操作，其他角色此时仍可能产生影响本角色的事件。
    private void LateUpdate()
    {
        var token = handoff.CurrentFrame;
        if (!token.IsRunning) return;
        if (stateMachine.Current.Upper is DeathBehavior)
        {
            handoff.Invalidate();
            TryRest();
            return;
        }

        Observation = CharacterObservation.Capture(transform, WeaponMount, output.Animation.Progress.FallFraction);
        actions.Commit(token);
        handoff.MarkSubmitted(token);
    }

    // 各角色提交后统一判断一次。已死亡角色由下次更新直接接管。
    internal void FinishFrame()
    {
        if (!handoff.NeedsPlan || health.IsDead) return;
        handoff.Finish(DecidePlan(controls.Frame));
    }

    // 正常帧和恢复帧都只取一次受击，未获准的反应不留到下一轮。
    private BehaviorPlan DecidePlan(in CharacterInputFrame input) =>
        planner.Decide(stateMachine.Current, new BehaviorInput(input, health.TakeImpact()));

    // 逻辑时间、碰撞姿态和已求值的最后一帧必须同时满足。
    private void TryRest()
    {
        if (!output.Animation.Progress.Completed || !posture.IsLowered) return;
        if (modelAnimator && (characterAnimation == null ||
            !characterAnimation.HoldsFinalPose(output.Animation.Progress))) return;
        dormant = true;
    }

    // 主动死亡立即生效，最迟在下一次行为交接时接管身体。
    public void Die()
    {
        if (!health) health = GetComponent<CharacterHealth>();
        health.Die(Vector3.back);
    }

    // 每个固定步重新读取支撑和实速，沿用最近一次提交的目标与规则，不消费帧末计划。
    private void FixedUpdate()
    {
        if (dormant)
        {
            characterPhysics.StepPassive(Time.fixedDeltaTime, groundSupport);
            return;
        }
        var step = characterPhysics.PrepareStep(Time.fixedDeltaTime, groundSupport);
        // 首次行为交接前也按原来的零目标制动。
        var rule = output.Rule ?? moveRules.Brake;
        var change = rule(step, output.Motion, acceleration, resistance, turnRate);
        characterPhysics.ApplyStep(step, change);
    }

    // 登记新接触，供下一物理步预测刚体运动。
    private void OnCollisionEnter(Collision collision)
    {
        if (isActiveAndEnabled)
            characterPhysics.UpdateContacts(collision);
    }

    // 用求解后的接触点更新角色当前接触的表面。
    private void OnCollisionStay(Collision collision)
    {
        if (isActiveAndEnabled)
            characterPhysics.UpdateContacts(collision);
    }

    // 在角色离开表面时移除该碰撞体的约束。
    private void OnCollisionExit(Collision collision) => characterPhysics?.RemoveContacts(collision.collider);

    // 撤销普通计划和运动目标，保留停用前的身体进度供死亡接管。
    private void OnDisable()
    {
        handoff.Invalidate();
        controls?.Stop();
        actions?.Disable();
        stateMachine?.Stop();
        UsesAimCamera = false;
        output = new BehaviorOutput(output.Animation);
        poseState.Reset();
        moveRules.Reset();
        characterPhysics?.ResetMotion();
        characterAnimation?.Reset();
        characterAnimation = null;
    }
}
