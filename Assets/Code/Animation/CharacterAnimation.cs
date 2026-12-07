using UnityEngine;

// 管理基础动作、上身混合及随后参与同一模型输出的姿态约束。
public sealed class CharacterAnimation
{
    private static readonly int Ground = Animator.StringToHash("Base Layer.Ground");
    private static readonly int Roll = Animator.StringToHash("Base Layer.Roll");
    private static readonly int Aim = Animator.StringToHash("Upper Body.Aim");
    private static readonly int Side = Animator.StringToHash("SideSpeed");
    private static readonly int Forward = Animator.StringToHash("ForwardSpeed");
    private static readonly int WalkTurn = Animator.StringToHash("WalkTurnWeight");
    private static readonly int RunTurn = Animator.StringToHash("RunTurnWeight");
    private const float WalkLeftTurnRate = 28.81f; // 完全混入左转走姿所需的转速幅值，单位为度/秒。
    private const float WalkRightTurnRate = 28.43f;
    private const float RunTurnRate = 70.93f;

    private readonly Animator animator;
    private readonly CharacterRigPose rigPose;
    private float rigWeight = 1f;
    private readonly int upperLayer;
    private ActionIntent lastBase;
    private ActionIntent lastUpper;
    private float upperWeight;
    private float walkTurnWeight;
    private float runTurnWeight;

    // 绑定模型动画器和可选的姿态约束，角色位移和朝向仍交给刚体。
    public CharacterAnimation(Animator animator, CharacterRigPose rigPose = null)
    {
        this.animator = animator;
        this.rigPose = rigPose;
        animator.applyRootMotion = false;
        upperLayer = animator.GetLayerIndex("Upper Body");
    }

    // 提交基础动画与上身覆盖，再为当帧动画求值准备 IK 目标和权重。
    public void Apply(CharacterIntent intent, MotionSnapshot motion, float deltaTime, float fadeTime, float turnBlendTime)
    {
        animator.SetFloat(Side, motion.SideSpeed);
        animator.SetFloat(Forward, motion.ForwardSpeed);
        UpdateTurnWeights(motion.TurnRate, deltaTime, turnBlendTime);
        if (intent.Base.Action != lastBase.Action || intent.Base.Sequence != lastBase.Sequence)
        {
            int state = intent.Base.Action == CharacterAction.Roll ? Roll : Ground;
            animator.CrossFadeInFixedTime(state, fadeTime, 0, 0f);
            lastBase = intent.Base;
        }

        bool aiming = intent.Upper.Action == CharacterAction.Aim;
        if (aiming && (lastUpper.Action != intent.Upper.Action || lastUpper.Sequence != intent.Upper.Sequence))
            animator.Play(Aim, upperLayer, 0f);
        lastUpper = intent.Upper;

        // 全身接管当帧撤回上身覆盖，普通举枪和放枪逐渐改变权重。
        float target = aiming ? 1f : 0f;
        upperWeight = intent.UsesFullBody || fadeTime <= 0f
            ? target : Mathf.MoveTowards(upperWeight, target, deltaTime / fadeTime);
        animator.SetLayerWeight(upperLayer, upperWeight);

        // 全身接管时立即释放手脚，退出后随姿势过渡恢复当前目标。
        rigWeight = intent.UsesFullBody ? 0f : fadeTime <= 0f ? 1f
            : Mathf.MoveTowards(rigWeight, 1f, deltaTime / fadeTime);
        rigPose?.Apply(rigWeight);
    }

    // 将实际转速换算成走跑姿态权重，两种步态每帧都从当前权重匀速追踪目标。
    private void UpdateTurnWeights(float turnRate, float deltaTime, float turnBlendTime)
    {
        float walkRate = turnRate < 0f ? WalkLeftTurnRate : WalkRightTurnRate;
        float walkTarget = Mathf.Clamp(turnRate / walkRate, -1f, 1f);
        float runTarget = Mathf.Clamp(turnRate / RunTurnRate, -1f, 1f);
        if (turnBlendTime > 0f)
        {
            float maxChange = deltaTime / turnBlendTime;
            walkTarget = Mathf.MoveTowards(walkTurnWeight, walkTarget, maxChange);
            runTarget = Mathf.MoveTowards(runTurnWeight, runTarget, maxChange);
        }
        SetTurnWeights(walkTarget, runTarget);
    }

    // 同步缓存和动画器中的走转、跑转权重。
    private void SetTurnWeights(float walkWeight, float runWeight)
    {
        walkTurnWeight = walkWeight;
        runTurnWeight = runWeight;
        animator.SetFloat(WalkTurn, walkTurnWeight);
        animator.SetFloat(RunTurn, runTurnWeight);
    }

    // 清除播放记录与当前姿态影响，使重新启用从当前行为开始。
    public void Reset()
    {
        lastBase = default;
        lastUpper = default;
        SetTurnWeights(0f, 0f);
        upperWeight = 0f;
        animator.SetLayerWeight(upperLayer, 0f);
        rigWeight = 1f;
        rigPose?.Apply(0f);
    }
}
