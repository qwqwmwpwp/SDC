using UnityEngine;

// 组装角色行为、刚体与动画，统一安排渲染帧和物理步的交接。
[RequireComponent(typeof(Rigidbody))]
public class Player : MonoBehaviour
{
    [SerializeField] private Animator modelAnimator;
    [SerializeField] private CharacterInputPipeline[] inputPipelines = System.Array.Empty<CharacterInputPipeline>();
    [SerializeField, Min(0f)] private float walkSpeed = 2f;
    [SerializeField, Min(0f)] private float runSpeed = 5f;
    [SerializeField, Min(0f)] private float acceleration = 18f;
    [SerializeField, Min(0f)] private float braking = 24f;
    [SerializeField, Min(0f)] private float turnRate = 360f;
    [SerializeField, Min(0f)] private float rollSpeed = 3.8f;
    [SerializeField, Min(0.01f)] private float rollDuration = 1f;
    [SerializeField, Min(0f)] private float poseFadeTime = 0.12f;

    private readonly CharacterCommand command = new CharacterCommand();
    private BehaviorSystem behaviorSystem;
    private CharacterPhysics characterPhysics;
    private CharacterAnimation characterAnimation;
    public BehaviorSlots CurrentBehaviors => behaviorSystem?.Current ?? default;

    // 为每个角色创建独立行为实例，并绑定预制体的物理和动画组件。
    private void Awake()
    {
        characterPhysics = new CharacterPhysics(GetComponent<Rigidbody>());
        behaviorSystem = new BehaviorSystem(new IdleBehavior(),
            new RollBehavior(command, rollSpeed, rollDuration),
            new AimBehavior(command), new MoveBehavior(command, walkSpeed, runSpeed));
        if (modelAnimator && modelAnimator.runtimeAnimatorController)
            characterAnimation = new CharacterAnimation(modelAnimator);
    }

    // 启用时为首帧安排默认待机。
    private void OnEnable()
    {
        behaviorSystem.Start();
    }

    // 先发布本帧输入，再更新行为并派发运动和表现。
    private void Update()
    {
        CollectInput();
        MotionSnapshot motion = characterPhysics.ReadMotion();
        behaviorSystem.Update();
        var intent = new CharacterIntent(behaviorSystem.Current);
        characterPhysics.Target = intent.Motion;
        characterAnimation?.Apply(intent, motion, Time.deltaTime, poseFadeTime);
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
        characterPhysics.Step(Time.fixedDeltaTime, acceleration, braking, turnRate);
    }

    // 停用时释放槽位，并清除残留输入、持续目标和播放记录。
    private void OnDisable()
    {
        behaviorSystem.Stop();
        command.Clear();
        characterPhysics.Target = default;
        characterAnimation?.Reset();
    }
}
