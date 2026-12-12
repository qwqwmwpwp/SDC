using UnityEngine;
using RPG4.Backpack.Equipment;

// 组装角色行为、刚体与动画，统一安排渲染帧和物理步的交接。
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(CharacterHealth))]
[DefaultExecutionOrder(-5)] // 先发布行为和模型姿势，再由相机跟随角色。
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

    private readonly CharacterCommand command = new CharacterCommand();
    private BehaviorSystem behaviorSystem;
    private AttackBehavior attack;
    private AimBehavior aim;
    private CharacterEquipment equipment;
    private CharacterHealth health;
    private readonly StaggerBehavior stagger = new StaggerBehavior();
    private KnockdownBehavior knockdown;
    private DeathBehavior death;
    private Vector3 deathDirection;
    private bool deathPrepared;
    internal bool AllowsWeapon => isActiveAndEnabled && !IsDead &&
        behaviorSystem != null && behaviorSystem.Current.Upper != stagger && behaviorSystem.Current.Upper != knockdown;
    private Ray? sightLine;
    private CharacterInputPipeline shotView;
    private int sightFrame = -1;
    private int cancelledFrame = -1;
    private bool waitForTriggerRelease;
    private CharacterPhysics characterPhysics;
    private CharacterAnimation characterAnimation;
    internal bool UsesAimCamera { get; private set; } // 保存本帧生效结果，供未被输入管线刷新的跟随镜头读取。
    public bool IsDead { get; private set; }
    public BehaviorSlots CurrentBehaviors => behaviorSystem?.Current ?? default;
    public CharacterRigPose RigPose => rigPose;
    public CharacterWeaponMount WeaponMount => rigPose.WeaponMount;

    // 为每个角色创建独立行为实例，并绑定预制体的物理和动画组件。
    private void Awake()
    {
        equipment = GetComponent<CharacterEquipment>();
        health = GetComponent<CharacterHealth>();
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>());
        var posture = new CharacterPosture(GetComponent<CapsuleCollider>());
        knockdown = new KnockdownBehavior(posture, injuryTimings);
        death = new DeathBehavior(posture, injuryTimings);
        attack = new AttackBehavior(equipment, command, aimMovementSpeeds);
        aim = new AimBehavior(command, aimMovementSpeeds);
        behaviorSystem = new BehaviorSystem(new MoveBehavior(command, ReadMovementSpeed), attack, aim);
    }

    // 以当前走跑配置为基础读取行为已登记的有效速度。
    private float ReadMovementSpeed(bool walking) => aimMovementSpeeds.Resolve(walking, walking ? walkSpeed : runSpeed);

    // 启用时安排默认地面行为，并绑定当前模型的动画通道与步态标定。
    private void OnEnable()
    {
        if (equipment) equipment.WeaponChanged += CancelWeaponInput;
        behaviorSystem.Start();
        if (IsDead) TakeOverDeath();
        else if (knockdown.InProgress) behaviorSystem.TakeOver(knockdown.Takeover);
        if (modelAnimator && gaitSettings)
            characterAnimation = new CharacterAnimation(modelAnimator, gaitSettings, gaitDurations, gaitStartPhase,
                gaitRightContactPhase, runStops, runTurns, rigPose);
        else if (modelAnimator)
            Debug.LogError("模型缺少步态标定资源。", this);
    }

    // 先仲裁行为并派发运动和姿态，再更新镜头并采集同一帧的瞄准点。
    private void Update()
    {
        if (!IsDead && !knockdown.InProgress) CollectInput();
        if (!isActiveAndEnabled) return;
        behaviorSystem.Update();
        if (!isActiveAndEnabled) return;
        var intent = new CharacterIntent(behaviorSystem.Current);
        UsesAimCamera = command.WantsAim && intent.IsAiming;
        characterPhysics.Target = intent.Motion;
        characterAnimation?.Apply(intent, characterPhysics.ReadMotion(), characterPhysics.Forward,
            Time.deltaTime, poseFadeTime, turnBlendTime, resistance);
        if (AllowsWeapon && characterAnimation?.IsShouldered == true && WeaponMount && WeaponMount.SupportsAim)
            attack.PrepareShoulderedShot();
        if (!IsDead) UpdateViewAndAimPoint();
    }

    // 将已生效的瞄准状态交给输入管线，姿态仍需要目标时才提交最终坐标。
    private void UpdateViewAndAimPoint()
    {
        bool needsAimPoint = rigPose.NeedsAimPoint;
        bool needsSightLine = attack.HasPendingShot;
        Vector3? point = null;
        sightLine = null;
        shotView = null;
        foreach (CharacterInputPipeline pipeline in inputPipelines)
        {
            if (!pipeline || !pipeline.isActiveAndEnabled) continue;
            Ray? line = null;
            pipeline.AfterBehaviorUpdate(transform, UsesAimCamera, needsAimPoint, needsSightLine, ref point, ref line);
            if (line.HasValue)
            {
                sightLine = line;
                shotView = pipeline;
            }
        }
        if (IsDead || !isActiveAndEnabled) return;
        sightFrame = Time.frameCount;
        if (needsAimPoint && WeaponMount)
            WeaponMount.SetAimPoint(point);
    }

    // 在动画与 IK 求值后提交仍有许可的射击。
    private void LateUpdate()
    {
        int frame = Time.frameCount;
        if (!AllowsWeapon || sightFrame != frame || !sightLine.HasValue || !attack.HasPendingShot ||
            !shotView || !shotView.AllowsShotCommit) return;
        CharacterInputPipeline view = shotView;
        sightFrame = -1;
        if (!equipment.TryFire(frame, sightLine.Value, health, out WeaponShot shot)) return;
        // 扣弹及命中回调可能换枪或触发受击，旧枪的后坐不能落到新姿势上。
        if (AllowsWeapon && equipment.CurrentWeapon?.ItemId == shot.WeaponId && WeaponMount)
            WeaponMount.Kick();
        if (view && view.isActiveAndEnabled) view.ApplyShotRecoil(shot);
    }

    // 倒地期间让观察者跟踪骨骼上的胸部位置，保持卧姿也能被瞄准。
    internal Vector3 ObservedPoint(Vector3 standing)
    {
        if (knockdown == null || !knockdown.InProgress) return standing;
        Transform chest = WeaponMount ? WeaponMount.Chest : null;
        return chest ? chest.position : Vector3.Lerp(standing, transform.position + transform.up * 0.3f, knockdown.FallFraction);
    }

    // 各管线在空白帧上依次登记，各项齐备后一次写入本角色的黑板。
    private void CollectInput()
    {
        CharacterInputFrame frame = default;
        Vector3 forward = characterPhysics.Forward;
        foreach (CharacterInputPipeline pipeline in inputPipelines)
        {
            if (pipeline && pipeline.isActiveAndEnabled)
                pipeline.Collect(forward, ref frame);
        }
        if (IsDead || knockdown.InProgress || !isActiveAndEnabled) return;
        Vector3? observer = frame.HasLocalControl ? (Vector3?)null : ObservationView.ReadPosition();
        rigPose.SelectFootSampling(transform.position, frame.HasLocalControl, observer);
        bool blocked = frame.WeaponInputBlocked || Time.frameCount == cancelledFrame;
        bool weaponUnavailable = blocked || !equipment || equipment.CurrentWeapon == null;
        if (weaponUnavailable)
            waitForTriggerRelease = frame.FireHeld;
        else if (!frame.FireHeld || frame.FirePressed)
            waitForTriggerRelease = false;
        bool stunned = !AllowsWeapon;
        if (weaponUnavailable || waitForTriggerRelease || stunned || !WeaponMount ||
            !WeaponMount.SupportsAim || characterAnimation == null)
            frame.FirePressed = frame.FireHeld = false;
        if (weaponUnavailable || stunned)
            frame.ReloadPressed = false;
        frame.WantsAim &= !blocked && !stunned && WeaponMount && WeaponMount.SupportsAim;
        command.Apply(frame);
    }

    // 同步响应装备变更或输入取消，撤回当前与待进入的许可，并屏蔽旧扳机。
    internal void CancelWeaponInput()
    {
        cancelledFrame = Time.frameCount;
        waitForTriggerRelease |= command.WeaponInput.FireHeld;
        InterruptWeaponActions();
    }

    // 当帧撤回所有待发、瞄准和换弹请求，硬直结束后重新按当前输入申请。
    internal void InterruptWeaponActions()
    {
        characterAnimation?.ResetWeaponPose();
        command.CancelWeaponInput();
        sightFrame = -1;
        UsesAimCamera = false;
        behaviorSystem?.Cancel(attack);
        behaviorSystem?.Cancel(aim);
    }

    // 对仍存活的角色执行一次受伤裁定，倒地期间非致命命中只扣血。
    internal void ReceiveInjury(float damage, in BulletImpact impact, CharacterCombatStats stats)
    {
        if (knockdown == null || !isActiveAndEnabled || IsDead || knockdown.InProgress) return;
        Vector3 local = transform.InverseTransformDirection(impact.Direction);
        if (damage >= stats.knockdownDamage && stats.knockdownDamage > stats.staggerDamage)
        {
            knockdown.Begin(local.z > 0f, stats.groundedSeconds);
            TakeOverBody(knockdown);
            return;
        }

        bool heavy = damage >= stats.staggerDamage && stats.staggerSeconds > 0f;
        if (heavy)
        {
            stagger.Extend(stats.staggerSeconds);
            behaviorSystem.TakeOver(stagger.Takeover);
            InterruptWeaponActions();
            if (IsDead || knockdown.InProgress || !isActiveAndEnabled) return;
        }
        rigPose.Hit(impact.Region, local, transform.InverseTransformPoint(impact.Point).x, heavy);
    }

    // 非弹丸来源沿当前角色后方触发独立死亡行为。
    public void Die() => Die(-transform.forward);

    // 立即发布死亡，禁用期间发生的死亡在启用后的首帧接管姿势。
    internal void Die(Vector3 incoming)
    {
        if (IsDead) return;
        IsDead = true;
        deathDirection = incoming;
        if (!health) health = GetComponent<CharacterHealth>();
        health.MarkDead();
        if (death != null && isActiveAndEnabled) TakeOverDeath();
    }

    // 锁定死亡片段一次，重新启用时按原进度恢复同一行为。
    private void TakeOverDeath()
    {
        if (!deathPrepared)
        {
            bool low = knockdown.IsLowPose;
            float fraction = knockdown.FallFraction;
            bool faceDown = fraction > 0.15f ? knockdown.FaceDown : Vector3.Dot(deathDirection, transform.forward) > 0f;
            death.Begin(low, faceDown, knockdown.StandingFallProgress);
            deathPrepared = true;
        }
        TakeOverBody(death);
    }

    // 同步撤回运动与输入并替换当前及待执行的全身动作。
    private void TakeOverBody(InjuryBehavior behavior)
    {
        command.Clear();
        characterPhysics.Target = default;
        sightFrame = -1;
        UsesAimCamera = false;
        characterAnimation?.ResetWeaponPose();
        rigPose.ClearHit();
        rigPose.Apply(0f, 0f);
        behaviorSystem.TakeOver(behavior.Takeover);
    }

    // 只在固定步将最新的持续目标作用到刚体。
    private void FixedUpdate()
    {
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

    // 停用时释放槽位，并清除残留输入、持续目标和播放记录。
    private void OnDisable()
    {
        if (equipment) equipment.WeaponChanged -= CancelWeaponInput;
        StopCharacter();
    }

    // 同步清空行为、枪械许可、运动和姿态，供组件停用时释放本次运行。
    private void StopCharacter()
    {
        cancelledFrame = Time.frameCount;
        waitForTriggerRelease = true;
        sightFrame = -1;
        behaviorSystem?.Stop();
        UsesAimCamera = false;
        command.Clear();
        if (characterPhysics != null)
        {
            characterPhysics.Target = default;
            characterPhysics.ResetMotion();
        }
        rigPose.ClearHit();
        characterAnimation?.Reset();
        characterAnimation = null;
    }
}
