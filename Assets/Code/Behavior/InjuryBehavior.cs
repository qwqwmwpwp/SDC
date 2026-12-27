using UnityEngine;

// 受伤行为在取得身体部位后统一中断姿态和装备操作。
internal abstract class InjuryBehavior : BehaviorBase
{
    internal sealed override bool InterruptsPose => true;
    internal sealed override bool BlocksEquipment => true;

    // 默认独占到自然完成，死亡由角色入口统一接管。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => false;
}

// 硬直只占用上身。普通续接和停用恢复沿用原截止时间。
internal sealed class StaggerBehavior : InjuryBehavior
{
    private readonly CharacterCombatStats stats;
    private double until;

    // 实际接管时读取硬直持续时间。
    internal StaggerBehavior(CharacterCombatStats stats) => this.stats = stats;

    // 刚好到期又受击时，同一实例也要重新进入。
    internal override BehaviorRequest Evaluate(in BehaviorInput input)
    {
        bool running = Time.timeAsDouble < until;
        return running || input.Impact.Control == InjuryControl.Stagger
            ? new BehaviorRequest(this, BehaviorParts.UpperBody, restart: !running) : default;
    }

    // 硬直期间只有击倒可以抢占上身。
    internal override bool CanBeInterruptedBy(BehaviorBase candidate) => candidate is KnockdownBehavior;

    // 首次进入与续接使用相同的延长规则。
    internal override void Enter(in BehaviorPlan plan) => Continue(plan);

    // 实际交付时开始计时，连续受击只延长截止时间。
    internal override void Continue(in BehaviorPlan plan)
    {
        if (plan.Impact.Control == InjuryControl.Stagger)
            until = System.Math.Max(until, Time.timeAsDouble + stats.staggerSeconds);
    }

    // 下身仍按原有输入移动。
    internal override BehaviorOutput Update(in BehaviorFrame frame) => default;

    // 仅在击倒真正接管时取消尚未结束的硬直。
    internal void Clear() => until = 0d;
}

// 活着的角色独占全身，按倒下、卧地、起身的顺序恢复控制。
internal sealed class KnockdownBehavior : InjuryBehavior
{
    private readonly CharacterCombatStats stats;
    private readonly System.Func<bool> canStand;
    private bool canRise;
    private readonly InjuryMotionTiming[] timings;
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

    // 倒下至起身期间保持零运动目标，由物理步统一制动。
    internal KnockdownBehavior(CharacterCombatStats stats, InjuryMotionTiming[] timings,
        System.Func<bool> canStand)
    {
        this.stats = stats;
        this.timings = timings;
        this.canStand = canStand;
    }

    // 倒地期间再次受击不重启动作。到期的同一帧允许重新击倒。
    internal override BehaviorRequest Evaluate(in BehaviorInput input)
    {
        bool running = InProgress;
        return running || input.Impact.Control == InjuryControl.Knockdown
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
        var progress = new BodyProgress(stage, faceDown, sequence, time, duration);
        var animation = new AnimationDemand(progress: progress);
        return new BehaviorOutput(animation, capsule: capsule);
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

// 死亡永久占用全身。输入和旧行为由角色入口与状态机统一退出。
internal sealed class DeathBehavior : InjuryBehavior
{
    // 仅由生命状态触发，不参加普通行为竞争。
    internal override BehaviorRequest Evaluate(in BehaviorInput input) => default;

    internal override BehaviorOutput Update(in BehaviorFrame frame) => BehaviorOutput.Death;
}
