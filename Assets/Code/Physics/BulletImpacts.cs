using System;
using System.Collections.Generic;
using UnityEngine;

// 在所有弹丸命中固定后按目标派发，单弹单目标命中无需创建集合。
internal struct BulletImpacts
{
    private TargetDamage first;
    private Dictionary<CharacterHealth, TargetDamage> others;

    // 把当前弹丸追加到对应目标，同一发内保留各部位自己的伤害。
    internal void Add(in BulletImpact impact)
    {
        if (!first.Target || first.Target == impact.Target)
        {
            first.Add(impact);
            return;
        }
        others ??= new Dictionary<CharacterHealth, TargetDamage>();
        others.TryGetValue(impact.Target, out TargetDamage damage);
        damage.Add(impact);
        others[impact.Target] = damage;
    }

    // 全发查询完成后，逐个目标立即结算这一发的全部接触。
    internal void ApplyDamage()
    {
        first.ApplyDamage();
        if (others == null) return;
        foreach (TargetDamage damage in others.Values)
            damage.ApplyDamage();
    }

    // 保留这个目标的每一颗命中，常见的单弹命中直接存在结构体内。
    private struct TargetDamage
    {
        private BulletImpact firstHit;
        private List<BulletImpact> additionalHits;
        internal CharacterHealth Target => firstHit.Target;

        // 只在第二颗弹丸命中同一目标时分配追加列表。
        internal void Add(in BulletImpact impact)
        {
            if (!Target) firstHit = impact;
            else (additionalHits ??= new List<BulletImpact>()).Add(impact);
        }

        // 将同一发的接触一次交给角色结算，隔离不同目标的回调。
        internal void ApplyDamage()
        {
            if (!Target) return;
            try { Target.ApplyDamage(firstHit, additionalHits); }
            catch (Exception error) { Debug.LogException(error, Target); }
        }
    }
}
