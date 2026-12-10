using System;
using System.Collections.Generic;
using UnityEngine;

// 在所有弹丸命中固定后按目标派发，单目标发射无需创建集合。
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

    // 全发查询完成后再扣血，避免死亡与硬直回调改变同一发的查询结果。
    internal void Apply()
    {
        first.Apply();
        if (others == null) return;
        foreach (TargetDamage damage in others.Values)
            damage.Apply();
    }

    // 累加同一发对一个目标的部位伤害，并记录最重的一处反馈。
    private struct TargetDamage
    {
        private BulletImpact strongest;
        private float total, peak;
        internal CharacterHealth Target => strongest.Target;

        // 按该弹丸命中部位对应的倍率累计。
        internal void Add(in BulletImpact impact)
        {
            float damage = impact.Target.DamageFor(impact);
            total += damage;
            if (damage <= peak) return;
            peak = damage;
            strongest = impact;
        }

        // 只向目标提交一次受伤反应，隔离目标回调中的异常。
        internal void Apply()
        {
            if (!strongest.Target || total <= 0f) return;
            try { strongest.Target.Receive(total, strongest); }
            catch (Exception error) { Debug.LogException(error, strongest.Target); }
        }
    }
}
