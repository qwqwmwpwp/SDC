using UnityEngine;

// 活着的角色独占全身，按倒下、卧地、起身的顺序恢复控制。
internal sealed class KnockdownBehavior : InjuryBehavior
{
    private readonly CharacterCombatStats stats;
    private readonly System.Func<bool> canStand;
    private bool canRise;
    private readonly InjuryMotionTiming[] timings;
    private readonly MotionRule brake;
    private BodyStage stage;
    private uint sequence;
    private InjuryMotionTiming Fall => InjuryMotionTiming.Read(timings, BodyStage.Falling, faceDown);
    private InjuryMotionTiming Rise => InjuryMotionTiming.Read(timings, BodyStage.GettingUp, faceDown);
    private double started;
    private float groundSeconds;
    private bool faceDown;
    private bool InProgress => stage == BodyStage.Falling || stage == BodyStage.Grounded ||
        stage == BodyStage.GettingUp && Elapsed < Rise.duration;
    private float Elapsed => (float)(Time.timeAsDouble - started);

    // 倒下至起身期间始终使用全身动作的制动规则。
    internal KnockdownBehavior(CharacterCombatStats stats, InjuryMotionTiming[] timings, MotionRule brake,
        System.Func<bool> canStand)
    {
        this.stats = stats;
        this.timings = timings;
        this.brake = brake;
        this.canStand = canStand;
    }

    // 门槛配置无效时保留独立的硬直反应。
    internal bool TriggeredBy(in InjuryImpact impact) => impact.Damage > 0f &&
        impact.Damage >= stats.knockdownDamage && stats.knockdownDamage > stats.staggerDamage;

    // 倒地期间再次受击不重启动作。到期的同一帧允许重新击倒。
    internal override BehaviorRequest Evaluate(in BehaviorInput input)
    {
        bool running = InProgress;
        return running || TriggeredBy(input.Impact)
            ? new BehaviorRequest(this, BehaviorParts.FullBody, restart: !running) : default;
    }

    // 只有新获准的击倒才初始化时钟，重新启用后续接已有的倒地进度。
    internal override void Enter(in BehaviorPlan plan)
    {
        if (plan.Restart == BehaviorParts.FullBody)
        {
            sequence++;
            started = Time.timeAsDouble;
            faceDown = plan.Impact.LocalDirection.z > 0f;
            groundSeconds = Mathf.Max(0f, stats.groundedSeconds);
            stage = BodyStage.Falling;
        }
        CaptureSpace();
    }

    // 续接时只复查起身空间，不重复消费受击。
    internal override void Continue(in BehaviorPlan plan) => CaptureSpace();

    // 在交接时检查起身空间，卧地时间未满时跳过查询。跨越倒下和卧地两个阶段也只查一次。
    private void CaptureSpace()
    {
        bool due = stage == BodyStage.Grounded ? Elapsed >= groundSeconds :
            stage == BodyStage.Falling && Elapsed >= Fall.duration + groundSeconds;
        canRise = due && canStand();
    }

    // 卧地时收低胶囊，开始起身时恢复已确认可用的站立空间。
    internal override BehaviorOutput Update(in BehaviorFrame frame)
    {
        Advance();
        CapsuleDemand capsule = stage == BodyStage.GettingUp ? CapsuleDemand.Stand :
            stage == BodyStage.Grounded || Elapsed >= Fall.lowPoseTime ? CapsuleDemand.Lower : CapsuleDemand.Keep;
        float duration = stage == BodyStage.GettingUp ? Rise.duration : Fall.duration;
        float time = stage == BodyStage.Grounded ? duration : Elapsed;
        var progress = new BodyProgress(stage, faceDown, false, sequence, time, duration);
        var animation = new AnimationDemand(BaseAnimation.FullBody, progress: progress);
        return new BehaviorOutput(animation, rule: brake, capsule: capsule);
    }

    // 按累计时钟跨越倒地阶段，空间受阻时继续保持卧姿。
    private void Advance()
    {
        if (stage == BodyStage.Falling)
        {
            if (Elapsed < Fall.duration) return;
            stage = BodyStage.Grounded;
            started += Fall.duration;
        }
        if (stage == BodyStage.Grounded && canRise)
        {
            sequence++;
            stage = BodyStage.GettingUp;
            started = Time.timeAsDouble;
        }
    }
}
