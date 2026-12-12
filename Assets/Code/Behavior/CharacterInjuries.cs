using UnityEngine;

// 将已结算的生命变化转换为一次性反应申请，持续状态只由获准的行为推进。
internal sealed class CharacterInjuries
{
    internal readonly StaggerBehavior Stagger = new StaggerBehavior();
    internal readonly KnockdownBehavior Knockdown;
    internal readonly DeathBehavior Death;
    private ReactionDemand? reaction;

    // 倒地和死亡共用同一份只读动作时长标定。
    internal CharacterInjuries(InjuryMotionTiming[] timings)
    {
        Knockdown = new KnockdownBehavior(timings);
        Death = new DeathBehavior(timings);
    }

    // 在角色仲裁前按累计伤害和最强事件登记一次反应申请。
    internal void Resolve(CharacterEffects effects, CharacterCombatStats stats, bool dead)
    {
        if (dead)
            RequestDeath(effects.ForcedDeath ? Vector3.back : effects.Strongest.LocalDirection);
        else if (effects.Damage > 0d)
            Receive(effects.Strongest, stats);
    }

    // 生命损失已独立落地，本次只根据最强事件申请身体反应。
    private void Receive(in InjuryImpact impact, CharacterCombatStats stats)
    {
        if (Death.InProgress || Knockdown.InProgress || Knockdown.Requested) return;
        if (impact.Damage >= stats.knockdownDamage && stats.knockdownDamage > stats.staggerDamage)
        {
            Knockdown.Request(impact.LocalDirection.z > 0f, stats.groundedSeconds);
            reaction = null;
            return;
        }
        bool heavy = impact.Damage >= stats.staggerDamage && stats.staggerSeconds > 0f;
        if (heavy) Stagger.Request(stats.staggerSeconds);
        reaction = new ReactionDemand(impact.Region, impact.LocalDirection, impact.Lateral, heavy, impact.Time);
    }

    // 死亡不可逆，按当前实际倒下或起身进度衔接，未批准的倒地不改变起始姿态。
    private void RequestDeath(Vector3 localDirection)
    {
        if (Death.InProgress) return;
        reaction = null;
        bool faceDown = Knockdown.FallFraction > 0.15f ? Knockdown.FaceDown : localDirection.z > 0f;
        Death.Request(Knockdown.IsLowPose, faceDown, Knockdown.StandingFallProgress);
    }

    // 只保留已接管身体的反应，倒地角色在推进动作前检查自己的起身空间。
    internal ReactionDemand? PrepareFrame(BehaviorBase upper, CharacterPosture posture)
    {
        var value = reaction;
        reaction = null;
        if (upper != Stagger) Stagger.ClearRequest();
        if (upper != Knockdown) Knockdown.ClearRequest();
        if (upper == Death || upper == Knockdown)
        {
            Stagger.Clear();
            if (upper == Knockdown) Knockdown.CaptureSpace(posture);
            return null;
        }
        if (value.HasValue && value.Value.Heavy && upper != Stagger) return null;
        return value;
    }

    // 停用只丢弃未执行的普通申请，已经生效的持续伤情和不可逆的死亡保留。
    internal void DiscardRequests()
    {
        reaction = null;
        Stagger.ClearRequest();
        Knockdown.ClearRequest();
    }
}
