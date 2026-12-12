using UnityEngine;

// 独立驱动本角色的伤情、行为、刚体和表现，帧末提交依赖模型姿态的操作。
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(CharacterHealth), typeof(CharacterPlanPhase))]
[DefaultExecutionOrder(-5)]
public class Player : MonoBehaviour
{
    // 死亡动作结束并确认末姿后，仅保留被动物理。
    private enum RunState { Active, Dying, Dormant }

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

    // Ready 即使没有变化也表示判断已完成，首次启用和中断恢复需重新建立占用。
    private enum FramePhase { None, Running, Submitted, Ready }

    private BehaviorPlanner planner;
    private BehaviorExecutor executor;
    private BehaviorChanges changes;
    private AttackBehavior attack;
    private CharacterEquipment equipment;
    private CharacterWeaponActions actions;
    private CharacterHealth health;
    private CharacterPhysics characterPhysics;
    private CharacterPosture posture;
    private CharacterAnimation characterAnimation;
    private CharacterInjuries injuries;
    private CharacterView view;
    private readonly CharacterPoseState poseState = new CharacterPoseState();
    private BehaviorOutput output;
    private RunState state;
    private FramePhase phase;

    internal CharacterInputControl Controls { get; private set; }
    internal CharacterObservation Observation { get; private set; }
    internal bool HasActionPose => characterAnimation != null;
    internal bool IsAttacking => attack != null && attack.IsAttacking;
    internal bool AllowsWeapon => isActiveAndEnabled && health && health.isActiveAndEnabled &&
        !health.IsDead && !health.DeathRequested && !CurrentBehaviors.BlocksEquipment &&
        Controls != null && Controls.AllowsWeapon;
    public BehaviorSlots CurrentBehaviors => executor?.Current ?? default;
    internal bool UsesAimCamera { get; private set; }
    public bool IsDead => health && health.IsDead;
    public CharacterRigPose RigPose => rigPose;
    public CharacterWeaponMount WeaponMount => rigPose.WeaponMount;

    // 外部调速只修改本实例的原有序列化字段，下轮参数采集时生效。
    public float WalkSpeed { get => walkSpeed; set => walkSpeed = ValidSpeed(value); }
    public float RunSpeed { get => runSpeed; set => runSpeed = ValidSpeed(value); }
    // 刚体在下一次固定步读取加速度和每秒转向角度。
    public float Acceleration { get => acceleration; set => acceleration = ValidSpeed(value); }
    public float TurnRate { get => turnRate; set => turnRate = ValidSpeed(value); }

    // 拒绝非有限值和负数，保留显式停止。
    private static float ValidSpeed(float value) => value > 0f && !float.IsInfinity(value) ? value : 0f;

    // 单独更新瞄准速度，某一档传入空值即可恢复继承基础速度。
    public void SetAimMovementSpeeds(float? walk, float? run) => aimMovementSpeeds.Set(walk, run);

    // 各角色独立持有判断与执行模块，两者共用一组行为实例。
    private void Awake()
    {
        GetComponent<CharacterPlanPhase>().Bind(this);
        health = GetComponent<CharacterHealth>();
        equipment = GetComponent<CharacterEquipment>();
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>());
        posture = new CharacterPosture(GetComponent<CapsuleCollider>());
        injuries = new CharacterInjuries(injuryTimings);
        Controls = new CharacterInputControl(inputPipelines);
        actions = new CharacterWeaponActions(this, equipment, health, WeaponMount, poseState);
        view = new CharacterView(transform, inputPipelines, WeaponMount, actions, Controls);
        var movement = new MoveBehavior();
        attack = new AttackBehavior(actions);
        planner = new BehaviorPlanner(movement, injuries.Death, injuries.Knockdown,
            injuries.Stagger, attack, new AimBehavior(actions));
        executor = new BehaviorExecutor(movement);
    }

    // 重新绑定表现并发布初始观察点，保留尚未结算的伤害和持续伤情。
    private void OnEnable()
    {
        state = RunState.Active;
        Controls.Enable();
        if (equipment) equipment.WeaponChanged += Controls.CancelWeaponInput;
        if (modelAnimator && gaitSettings)
            characterAnimation = new CharacterAnimation(modelAnimator, gaitSettings, gaitDurations, gaitStartPhase,
                gaitRightContactPhase, runStops, runTurns, rigPose);
        else if (modelAnimator)
            Debug.LogError("模型缺少步态标定资源。", this);
        Observation = CharacterObservation.Capture(transform, WeaponMount, injuries.Knockdown);
    }

    // 常规帧只消费上轮变化，死亡接管后仅推进终止动作。
    private void Update()
    {
        if (state == RunState.Dormant) return;
        bool restore = phase != FramePhase.Ready;
        phase = FramePhase.Running;
        try
        {
            if (state == RunState.Dying) UpdateDeath(false);
            else UpdateActive(restore);
        }
        catch
        {
            phase = FramePhase.None;
            throw;
        }
    }

    // 恢复时只读取已经生效的伤情，交付后发生的主动死亡可在交接前接管。
    private void UpdateActive(bool restore)
    {
        if (restore || health.DeathRequested)
        {
            ResolveAndDecide();
            if (phase != FramePhase.Running) return;
        }

        executor.Begin(changes);
        if (phase != FramePhase.Running) return;
        var reaction = injuries.PrepareFrame(CurrentBehaviors.Upper, posture, changes.Injury);
        if (CurrentBehaviors.Upper?.IsTerminal == true)
        {
            changes = default;
            UpdateDeath(true);
            return;
        }

        // 采集会覆盖旧输入，必须先丢弃交付后已撤销的选槽请求。
        var selection = Controls.AllowsWeapon ? changes.Selection : null;
        var order = CurrentBehaviors.PartsOf(attack) != 0 ? changes.Order : default;
        changes = default;
        Controls.Collect(characterPhysics.Forward);
        if (phase != FramePhase.Running) return;
        if (selection.HasValue && AllowsWeapon && equipment)
            equipment.TrySelectWeapon(selection.Value, out _);
        if (phase != FramePhase.Running) return;

        if (!equipment || !equipment.isActiveAndEnabled || equipment.CurrentWeapon == null)
            Controls.WaitForRelease();
        var frame = new BehaviorFrame(Controls.Frame, walkSpeed, runSpeed, aimMovementSpeeds, order.AimCamera);
        output = executor.Execute(frame);
        if (phase != FramePhase.Running) return;
        posture.Apply(output.Capsule);
        if (order.Weapon != null) actions.Apply(order, Controls.Frame.WithdrawFire);
        if (phase != FramePhase.Running) return;
        UsesAimCamera = output.UsesAimCamera;
        characterPhysics.Target = output.Motion;
        Present(Controls.TakePoseInterrupt() || executor.InterruptedPose, reaction);
        if (phase == FramePhase.Running) view.Refresh(UsesAimCamera, characterAnimation?.Presented == true);
    }

    // 首次死亡时撤销控制和运动，后续沿用原时钟与碰撞姿态。
    private void UpdateDeath(bool entering)
    {
        if (entering)
        {
            state = RunState.Dying;
            Controls.Stop();
            UsesAimCamera = false;
            characterPhysics.Target = default;
        }
        output = executor.Execute(default);
        posture.Apply(output.Capsule);
        Present(entering, null);
    }

    // 逻辑姿态在没有模型时仍推进，表现层按同一份结果选取动作。
    private void Present(bool interrupt, ReactionDemand? reaction)
    {
        poseState.Advance(output.IsAiming, interrupt, Time.deltaTime);
        if (characterAnimation == null) return;
        var frame = new AnimationFrame(characterPhysics.ReadMotion(), output.Motion.Velocity,
            characterPhysics.Forward, Time.deltaTime, poseFadeTime, turnBlendTime, resistance);
        characterAnimation.Apply(output, frame, poseState, reaction, transform.position, Controls.Frame.HasLocalControl);
    }

    // 在模型求值后提交本轮操作，其他角色此时仍可能产生影响本角色的事件。
    private void LateUpdate()
    {
        if (phase != FramePhase.Running) return;
        if (state == RunState.Dying)
        {
            phase = FramePhase.None;
            TryRest();
            return;
        }

        Observation = CharacterObservation.Capture(transform, WeaponMount, injuries.Knockdown);
        actions.Commit();
        if (phase == FramePhase.Running) phase = FramePhase.Submitted;
    }

    // 所有角色完成操作提交后才结算并交付，停用回调会取消本轮交接。
    internal void FinishFrame()
    {
        if (phase != FramePhase.Submitted) return;
        ResolveAndDecide();
        if (phase == FramePhase.Submitted) phase = FramePhase.Ready;
    }

    // 生命只结算一次。重判使用本次伤情和实际占用，不再消费生命队列。
    private void ResolveAndDecide()
    {
        var atStart = phase;
        bool changed = health.TryResolve(out var change);
        var injury = changed ? injuries.Resolve(change) : changes.Injury;

        // 普通通知可能撤销输入。致死通知则必须等衔接参数保存后再发，以免停用时丢失。
        if (changed && !change.Dead) health.PublishChange();
        if (phase != atStart) return;
        var input = phase == FramePhase.Submitted && !health.IsDead ? Controls.Frame : default;
        changes = planner.Decide(CurrentBehaviors, input, injury);
        if (changed && change.Dead) health.PublishChange();
    }

    // 逻辑时间、碰撞姿态和已求值的最后一帧必须同时满足。
    private void TryRest()
    {
        var progress = output.Body;
        if (progress.Elapsed < progress.Duration || !posture.IsLowered) return;
        if (modelAnimator && (characterAnimation == null || !characterAnimation.HoldsFinalPose(progress))) return;
        state = RunState.Dormant;
    }

    // 主动死亡立即撤销操作许可，在最近一次结算或交接时接管。
    public void Die()
    {
        if (!health) health = GetComponent<CharacterHealth>();
        health.RequestDeath();
    }

    // 只在固定步将最新的持续目标作用到刚体。
    private void FixedUpdate()
    {
        if (state == RunState.Dormant)
        {
            characterPhysics.StepPassive(Time.fixedDeltaTime, groundSupport);
            return;
        }
        characterPhysics.Step(Time.fixedDeltaTime, acceleration, resistance, groundSupport, turnRate);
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

    // 只保留尚未进入的不可逆死亡交接，已经生效的持续伤情仍使用原时钟。
    private void OnDisable()
    {
        phase = FramePhase.None;
        if (changes.Injury.Target?.IsTerminal != true) changes = default;
        if (equipment && Controls != null) equipment.WeaponChanged -= Controls.CancelWeaponInput;
        Controls?.Stop();
        executor?.Stop();
        UsesAimCamera = false;
        output = default;
        poseState.Reset();
        if (characterPhysics != null)
        {
            characterPhysics.Target = default;
            characterPhysics.ResetMotion();
        }
        characterAnimation?.Reset();
        characterAnimation = null;
    }
}
