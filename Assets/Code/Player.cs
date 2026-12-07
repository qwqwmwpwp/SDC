using UnityEngine;

// 组装角色行为、刚体与动画，统一安排渲染帧和物理步的交接。
[RequireComponent(typeof(Rigidbody))]
[DefaultExecutionOrder(-5)] // 先发布行为和模型姿势，再由相机跟随角色。
public class Player : MonoBehaviour
{
    [SerializeField] private Animator modelAnimator;
    [UnityEngine.Serialization.FormerlySerializedAs("animationSet")]
    [SerializeField] private CharacterAnimationSet gaitSettings;
    [SerializeField, HideInInspector] private GaitFootContacts[] controllerGaits; // 由模型控制器的移动状态生成。
    [SerializeField] private CharacterRigPose rigPose = new CharacterRigPose();
    [SerializeField] private CharacterInputPipeline[] inputPipelines = System.Array.Empty<CharacterInputPipeline>();
    [SerializeField, Min(0f)] private float walkSpeed = 2f;
    [SerializeField, Min(0f)] private float runSpeed = 5f;
    [SerializeField, Min(0f)] private float acceleration = 18f;
    [SerializeField, Min(0f), Tooltip("移动减速度（米/秒²）。在可站稳的地面松手时作用于刚体实际沿面速度。")]
    private float resistance = 6f;
    [SerializeField, Min(0f), Tooltip("脚下支撑能够抵消的沿坡重力加速度（米/秒²）。")]
    private float groundSupport = 6f;
    [SerializeField, Min(0f)] private float turnRate = 360f;
    [SerializeField, Min(0f)] private float rollSpeed = 3.8f;
    [SerializeField, Min(0.01f)] private float rollDuration = 1f;
    [SerializeField, Min(0f)] private float poseFadeTime = 0.12f;
    [SerializeField, Min(0f), Tooltip("从直行混入单侧完整转向姿态的秒数，0 表示立即切换。")]
    private float turnBlendTime = 0.12f;

    private readonly CharacterCommand command = new CharacterCommand();
    private BehaviorSystem behaviorSystem;
    private CharacterPhysics characterPhysics;
    private CharacterAnimation characterAnimation;
    public BehaviorSlots CurrentBehaviors => behaviorSystem?.Current ?? default;
    public CharacterRigPose RigPose => rigPose;

    // 为每个角色创建独立行为实例，并绑定预制体的物理和动画组件。
    private void Awake()
    {
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>());
        behaviorSystem = new BehaviorSystem(new IdleBehavior(),
            new RollBehavior(command, rollSpeed, rollDuration),
            new AimBehavior(command), new MoveBehavior(command, walkSpeed, runSpeed));
    }

    // 启用时安排默认待机，并绑定当前模型的动画通道与步态标定。
    private void OnEnable()
    {
        behaviorSystem.Start();
        if (modelAnimator && gaitSettings)
            characterAnimation = new CharacterAnimation(modelAnimator, gaitSettings, controllerGaits, rigPose);
        else if (modelAnimator)
            Debug.LogError("模型缺少步态标定资源。", this);
    }

    // 先发布本帧输入，再更新行为并派发运动和表现。
    private void Update()
    {
        CollectInput();
        MotionSnapshot motion = characterPhysics.ReadMotion();
        behaviorSystem.Update();
        var intent = new CharacterIntent(behaviorSystem.Current);
        characterPhysics.Target = intent.Motion;
        characterAnimation?.Apply(intent, motion, Time.deltaTime, poseFadeTime, turnBlendTime);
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
        command.Apply(frame, forward);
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
        behaviorSystem.Stop();
        command.Clear();
        characterPhysics.Target = default;
        characterPhysics.ResetMotion();
        characterAnimation?.Reset();
        characterAnimation = null;
    }
}
