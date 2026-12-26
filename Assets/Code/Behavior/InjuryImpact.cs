using UnityEngine;

// 即时撤销武器许可与下一轮行为申请共用这次命中的判定。None 仍可产生局部反应。
internal enum InjuryControl : byte { None, Stagger, Knockdown }

// 数值结算后仅保留一次受击的局部信息，行为响应无需再访问来源或骨骼。
internal readonly struct InjuryImpact
{
    internal readonly HitRegion Region;
    internal readonly Vector3 LocalDirection, ReactionDirection;
    internal readonly float Lateral;
    internal readonly float Damage;
    internal readonly InjuryControl Control;
    private readonly int source;
    private readonly ulong item, sequence;

    // 记录单次事件总伤害和其中影响最大的一处接触。
    internal InjuryImpact(Transform target, in BulletImpact hit, float damage, CharacterCombatStats stats)
    {
        Region = hit.Region;
        LocalDirection = target.InverseTransformDirection(hit.Direction);
        ReactionDirection = hit.SeenReaction?.Direction ?? LocalDirection;
        Lateral = hit.SeenReaction?.Lateral ?? target.InverseTransformPoint(hit.Point).x;
        Damage = damage;
        Control = stats.ClassifyImpact(damage);
        source = hit.Shooter ? hit.Shooter.GetInstanceID() : 0;
        item = hit.Shot.WeaponId.Value;
        sequence = hit.Shot.Sequence;
    }

    // 同伤害时按来源、物品和事件序号选择，与角色遍历顺序无关。
    internal bool TakesPriorityOver(in InjuryImpact other)
    {
        if (Damage != other.Damage) return Damage > other.Damage;
        if (source != other.source) return source < other.source;
        if (item != other.item) return item < other.item;
        return sequence < other.sequence;
    }
}
