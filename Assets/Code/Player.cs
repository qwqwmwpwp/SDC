using UnityEngine;

// 独立驱动本角色的伤情、行为、刚体和表现，帧末提交依赖模型姿态的操作。
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(CharacterHealth))]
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

    private BehaviorSystem behaviorSystem;
    private CharacterHealth health;
    private CharacterPhysics characterPhysics;
    private CharacterPosture posture;
    private CharacterAnimation characterAnimation;
    private CharacterInjuries injuries;
    private CharacterView view;
    private readonly CharacterPoseState poseState = new CharacterPoseState();
    private BehaviorOutput output;
    private RunState state;
    private bool frameActive; // 回调中停用再启用也不能继续旧的一帧。

    internal CharacterInputControl Controls { get; private set; }
    internal CharacterObservation Observation { get; private set; }
    internal bool AllowsWeapon => isActiveAndEnabled && !IsDead && Controls != null &&
        !CurrentBehaviors.BlocksEquipment && Controls.AllowsWeapon;
    internal bool UsesAimCamera { get; private set; }
    public bool IsDead => health && health.IsDead;
    public BehaviorSlots CurrentBehaviors => behaviorSystem?.Current ?? default;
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

    // 每个角色独立创建运行状态，按优先级依次注册只依赖所需参数的行为。
    private void Awake()
    {
        health = GetComponent<CharacterHealth>();
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>());
        posture = new CharacterPosture(GetComponent<CapsuleCollider>());
        injuries = new CharacterInjuries(injuryTimings);
        var equipment = GetComponent<CharacterEquipment>();
        Controls = new CharacterInputControl(inputPipelines, equipment, WeaponMount);
        var actions = new CharacterWeaponActions(equipment, health, WeaponMount, poseState);
        view = new CharacterView(transform, inputPipelines, WeaponMount, actions, Controls);
        behaviorSystem = new BehaviorSystem(
            new MoveBehavior(Controls.Movement),
            injuries.Death,
            injuries.Knockdown,
            injuries.Stagger,
            new AttackBehavior(Controls.Attack, Controls.Aim, actions),
            new AimBehavior(Controls.Aim));
    }

    // 重新绑定表现并发布初始观察点，保留尚未结算的伤害和持续伤情。
    private void OnEnable()
    {
        state = RunState.Active;
        Controls.Enable();
        if (modelAnimator && gaitSettings)
            characterAnimation = new CharacterAnimation(modelAnimator, gaitSettings, gaitDurations, gaitStartPhase,
                gaitRightContactPhase, runStops, runTurns, rigPose);
        else if (modelAnimator)
            Debug.LogError("模型缺少步态标定资源。", this);
        Observation = CharacterObservation.Capture(transform, WeaponMount, injuries.Knockdown);
    }

    // 按自身状态推进一帧，更新中断时禁止帧末继续提交未完成的操作。
    private void Update()
    {
        if (state == RunState.Dormant) return;
        frameActive = true;
        try
        {
            if (state == RunState.Dying) UpdateDeath();
            else UpdateActive();
        }
        catch
        {
            frameActive = false;
            throw;
        }
    }

    // 先用上轮输入和新伤情交接行为，再用本轮移动与视向推进当前组合。
    private void UpdateActive()
    {
        health.ResolvePending(injuries);
        if (!frameActive) return;
        behaviorSystem.BeginFrame();
        if (!frameActive) return;
        var reaction = injuries.PrepareFrame(CurrentBehaviors.Upper, posture);
        if (CurrentBehaviors.Upper?.IsTerminal == true)
        {
            UpdateDeath();
            return;
        }

        Controls.BeginFrame();
        Controls.Collect(characterPhysics.Forward);
        if (!frameActive) return;
        if (AllowsWeapon) Controls.PrepareEquipment();
        if (!frameActive) return;
        Controls.Capture(walkSpeed, runSpeed, aimMovementSpeeds, characterAnimation != null);

        output = behaviorSystem.Execute();
        posture.Apply(output.Capsule);
        if (!behaviorSystem.Apply()) return;
        var intent = new CharacterIntent(output);
        UsesAimCamera = intent.UsesAimCamera;
        characterPhysics.Target = intent.Motion;
        Present(intent, Controls.InterruptPose || behaviorSystem.InterruptedPose, reaction);
        if (frameActive) view.Refresh(UsesAimCamera, characterAnimation?.Presented == true);
    }

    // 死亡接管时一次性撤销操作和运动，后续只推进终止动画与碰撞姿态。
    private void UpdateDeath()
    {
        bool entering = state == RunState.Active;
        if (entering)
        {
            state = RunState.Dying;
            Controls.Stop();
            UsesAimCamera = false;
            characterPhysics.Target = default;
        }
        output = behaviorSystem.Execute();
        posture.Apply(output.Capsule);
        Present(default, entering, null);
    }

    // 同一帧的运动和表现使用同一份意图，逻辑进度在没有模型时也能独立推进。
    private void Present(in CharacterIntent intent, bool interrupt, ReactionDemand? reaction)
    {
        poseState.Advance(intent.IsAiming, interrupt, Time.deltaTime);
        if (characterAnimation != null)
        {
            if ((output.Animation.Pose & PoseDemand.Feet) != 0)
            {
                Vector3? observer = Controls.LocalControl ? (Vector3?)null : ObservationView.ReadPosition();
                rigPose.SelectFootSampling(transform.position, Controls.LocalControl, observer);
            }
            var frame = new AnimationFrame(characterPhysics.ReadMotion(), intent.Motion.Velocity,
                characterPhysics.Forward, Time.deltaTime, poseFadeTime, turnBlendTime, resistance);
            characterAnimation.Apply(output.Animation, frame, poseState, reaction);
        }
    }

    // 模型求值后发布完整观察点并提交本轮操作，死亡角色只检查末姿。
    private void LateUpdate()
    {
        if (!frameActive) return;
        frameActive = false;
        if (state == RunState.Dying)
        {
            TryRest();
            return;
        }
        Observation = CharacterObservation.Capture(transform, WeaponMount, injuries.Knockdown);
        behaviorSystem.Commit();
    }

    // 逻辑时间、碰撞姿态与已求值的末帧必须同时满足；纯逻辑角色无需等待模型。
    private void TryRest()
    {
        var progress = output.Animation.Progress;
        if (progress.Elapsed < progress.Duration || !posture.IsLowered) return;
        if (modelAnimator && (characterAnimation == null || !characterAnimation.HoldsFinalPose(output.Animation)))
            return;
        state = RunState.Dormant;
    }

    // 主动死亡与命中使用同一结算边界，停用期间也能登记。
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

    // 停用时中止本帧和已进入的动作，保留待结算伤害和全身动作进度。
    private void OnDisable()
    {
        frameActive = false;
        Controls?.Stop();
        injuries?.DiscardRequests();
        behaviorSystem?.Stop();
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
