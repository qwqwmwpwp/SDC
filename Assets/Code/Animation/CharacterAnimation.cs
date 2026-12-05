using UnityEngine;

// 将基础动作、上身覆盖和刚体运动快照提交给角色动画器。
public sealed class CharacterAnimation
{
    private static readonly int Ground = Animator.StringToHash("Base Layer.Ground");
    private static readonly int Roll = Animator.StringToHash("Base Layer.Roll");
    private static readonly int Aim = Animator.StringToHash("Upper Body.Aim");
    private static readonly int Side = Animator.StringToHash("SideSpeed");
    private static readonly int Forward = Animator.StringToHash("ForwardSpeed");
    private static readonly int Turn = Animator.StringToHash("TurnRate");

    private readonly Animator animator;
    private readonly int upperLayer;
    private ActionIntent lastBase;
    private ActionIntent lastUpper;
    private float upperWeight;

    // 绑定独立的模型动画器，位移和旋转交给刚体。
    public CharacterAnimation(Animator animator)
    {
        this.animator = animator;
        animator.applyRootMotion = false;
        upperLayer = animator.GetLayerIndex("Upper Body");
    }

    // 持续更新混合参数，仅在动作切换或重新启动时改变播放状态。
    public void Apply(CharacterIntent intent, MotionSnapshot motion, float deltaTime, float fadeTime)
    {
        animator.SetFloat(Side, motion.SideSpeed);
        animator.SetFloat(Forward, motion.ForwardSpeed);
        animator.SetFloat(Turn, motion.TurnRate);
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
    }

    // 清除上次播放记录和覆盖权重，使重新启用从当前行为开始。
    public void Reset()
    {
        lastBase = default;
        lastUpper = default;
        upperWeight = 0f;
        animator.SetLayerWeight(upperLayer, 0f);
    }
}
