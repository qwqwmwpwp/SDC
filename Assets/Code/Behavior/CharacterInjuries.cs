using UnityEngine;

// 本次结算给出的单次反应。轻伤仅带局部表现，其他反应随获准的行为交付。
internal readonly struct InjuryResponse
{
    internal readonly InjuryBehavior Target;
    internal readonly ReactionDemand? Reaction;
    internal readonly float Duration, StartProgress;
    internal readonly bool FaceDown, StartsLow;

    // 持续时间以秒计，死亡衔接进度来自结算时实际执行的姿态。
    internal InjuryResponse(InjuryBehavior target, ReactionDemand? reaction = null, float duration = 0f,
        bool faceDown = false, bool startsLow = false, float startProgress = 0f)
    {
        Target = target;
        Reaction = reaction;
        Duration = duration;
        FaceDown = faceDown;
        StartsLow = startsLow;
        StartProgress = startProgress;
    }
}

// 将已结算的生命变化转换为一次性反应申请，持续状态只由获准的行为推进。
internal sealed class CharacterInjuries
{
    internal readonly StaggerBehavior Stagger = new StaggerBehavior();
    internal readonly KnockdownBehavior Knockdown;
    internal readonly DeathBehavior Death;

    // 倒地和死亡共用同一份只读动作时长标定。
    internal CharacterInjuries(InjuryMotionTiming[] timings)
    {
        Knockdown = new KnockdownBehavior(timings);
        Death = new DeathBehavior(timings);
    }

    // 只解释一次结算，行为是否获准由判断阶段决定，当前时钟保持不变。
    internal InjuryResponse Resolve(in HealthChange change)
    {
        var impact = change.Strongest;
        if (change.Dead)
        {
            var direction = change.Forced ? Vector3.back : impact.LocalDirection;
            bool faceDown = Knockdown.FallFraction > 0.15f ? Knockdown.FaceDown : direction.z > 0f;
            return new InjuryResponse(Death, faceDown: faceDown, startsLow: Knockdown.IsLowPose,
                startProgress: Knockdown.StandingFallProgress);
        }
        if (impact.Damage <= 0f || Death.InProgress || Knockdown.InProgress) return default;

        var stats = change.Stats;
        if (impact.Damage >= stats.knockdownDamage && stats.knockdownDamage > stats.staggerDamage)
            return new InjuryResponse(Knockdown, duration: Mathf.Max(0f, stats.groundedSeconds),
                faceDown: impact.LocalDirection.z > 0f);

        bool heavy = impact.Damage >= stats.staggerDamage && stats.staggerSeconds > 0f;
        var reaction = new ReactionDemand(impact.Region, impact.LocalDirection, impact.Lateral, heavy, impact.Time);
        return new InjuryResponse(heavy ? Stagger : null, reaction, heavy ? stats.staggerSeconds : 0f);
    }

    // 仅对实际接管的行为应用本次参数，持续硬直可直接续时。
    internal ReactionDemand? PrepareFrame(BehaviorBase upper, CharacterPosture posture, in InjuryResponse injury)
    {
        if (upper == Death || upper == Knockdown)
        {
            Stagger.Clear();
            if (upper == Knockdown) Knockdown.CaptureSpace(posture);
            else Knockdown.Clear();
            return null;
        }
        if (injury.Target != null && injury.Target != upper) return null;
        if (injury.Target == Stagger) Stagger.Extend(injury.Duration);
        return injury.Reaction;
    }
}
