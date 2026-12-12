using System;
using System.Collections.Generic;
using UnityEngine;

// 在命中时冻结反应所需的局部方向和位置，结算不再读取已经移动的骨骼。
internal readonly struct InjuryImpact
{
    internal readonly HitRegion Region;
    internal readonly Vector3 LocalDirection;
    internal readonly float Lateral;
    internal readonly float Damage;
    internal readonly double Time;
    private readonly int source;
    private readonly ulong item, sequence;

    // 记录单次事件总伤害和其中影响最大的一处接触。
    internal InjuryImpact(Transform target, in BulletImpact hit, float damage)
    {
        Region = hit.Region;
        LocalDirection = target.InverseTransformDirection(hit.Direction);
        Lateral = target.InverseTransformPoint(hit.Point).x;
        Damage = damage;
        Time = UnityEngine.Time.timeAsDouble;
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

// 累积本角色两次更新之间收到的伤害，不持有命中列表或可变装备。
internal sealed class CharacterEffects
{
    private readonly double[] regional = new double[(int)HitRegion.Abdomen + 1];
    internal bool HasHits { get; private set; }
    internal double Damage { get; private set; }
    internal InjuryImpact Strongest { get; private set; }
    internal bool ForcedDeath { get; private set; }

    // 同一发按目标合并，独立事件只累计生命损失，分别比较反应门槛。
    internal void Record(Transform target, CharacterCombatStats stats, in BulletImpact first,
        List<BulletImpact> additional)
    {
        BulletImpact representative = first;
        float peak = Add(stats, first);
        float total = peak;
        if (additional != null)
        {
            foreach (var hit in additional)
            {
                float damage = Add(stats, hit);
                total += damage;
                if (damage <= peak) continue;
                peak = damage;
                representative = hit;
            }
        }
        var impact = new InjuryImpact(target, representative, total);
        if (!HasHits || impact.TakesPriorityOver(Strongest)) Strongest = impact;
        HasHits = true;
        Damage += total;
    }

    // 部位完整度使用原始伤害，生命损失使用部位倍率。
    private float Add(CharacterCombatStats stats, in BulletImpact hit)
    {
        float value = Mathf.Max(0f, hit.BaseDamage);
        regional[(int)hit.Region] += value;
        return stats.Damage(value, hit.Region);
    }

    // 主动死亡与命中一起交给角色处理，方向沿角色后方。
    internal void RequestDeath() => ForcedDeath = true;

    // 一次性合并所有受损部位，保留稀疏编号中未使用的槽。
    internal void ApplyRegions(float[] damageByRegion, CharacterCombatStats stats)
    {
        for (int i = 0; i < regional.Length; i++)
        {
            if (regional[i] == 0d) continue;
            damageByRegion[i] = Mathf.Min(stats.Capacity((HitRegion)i), damageByRegion[i] + (float)regional[i]);
        }
    }

    // 释放数值以供下一轮写入，不重新分配数组。
    internal void Clear()
    {
        Array.Clear(regional, 0, regional.Length);
        HasHits = false;
        Damage = 0d;
        Strongest = default;
        ForcedDeath = false;
    }
}
