using System;
using System.Collections.Generic;
using UnityEngine;

// 每次伤害独立结算总生命和七部位完好度，只有身体反应等待行为判断。
[DisallowMultipleComponent, DefaultExecutionOrder(-6)]
public sealed class CharacterHealth : MonoBehaviour
{
    [SerializeField] private CharacterCombatStats stats;
    [SerializeField] private int faction = 1;
    private readonly float[] damageByRegion = new float[(int)HitRegion.Abdomen + 1]; // 沿用预制体的稀疏部位编号。
    private InjuryImpact strongest;
    internal InjuryImpact PendingImpact => strongest;
    internal CharacterCombatStats Stats => stats;
    internal bool IsAuthority { get; private set; } = true;
    // 供同步端立即读取并序列化，调用方不得写入或留作历史快照。
    internal float[] DamageByRegion => damageByRegion;
    internal bool IsDead { get; private set; }
    internal Vector3 DeathDirection { get; private set; }
    public int Faction => faction;
    public float CurrentHealth { get; private set; }
    public float MaxHealth => stats.maxHealth;
    // 只在订阅变化时更新快照。连发命中不重复分配，回调内增删不改变本轮通知顺序。
    private Action changed;
    private Delegate[] listeners = Array.Empty<Delegate>();
    public event Action Changed
    {
        add { changed += value; listeners = changed?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        remove { changed -= value; listeners = changed?.GetInvocationList() ?? Array.Empty<Delegate>(); }
    }

    // 只由出生流程在激活前指定。未配置的独立角色自行结算。
    internal void Configure(int team, bool authority)
    {
        faction = team;
        IsAuthority = authority;
    }

    // 副本直接采用主机已计算的总生命和七部位损伤，不再应用一次伤害倍率。
    internal void ApplySnapshot(float health, float[] damage, Vector3 direction)
    {
        if (IsAuthority || damage == null || damage.Length != damageByRegion.Length) return;
        CurrentHealth = health;
        IsDead = health <= 0f;
        DeathDirection = direction;
        Array.Copy(damage, damageByRegion, damageByRegion.Length);
        NotifyChanged();
    }

    // 外部可以在首次启用前主动结束生命，初始化时保留这个结果。
    private void Awake()
    {
        if (!stats)
        {
            Debug.LogError("受击角色缺少属性表。", this);
            enabled = false;
            return;
        }
        if (!IsDead) CurrentHealth = stats.maxHealth;
    }

    // 部位完好度与总生命独立。
    public float GetIntegrity(HitRegion region, out float capacity)
    {
        capacity = stats.Capacity(region);
        return capacity - damageByRegion[(int)region];
    }

    // 同一发对本角色只结算和通知一次，伤害最大的一处接触代表本次反应。
    internal ShotOutcome ApplyDamage(in BulletImpact first, List<BulletImpact> additional)
    {
        if (!IsAuthority || !isActiveAndEnabled || CurrentHealth <= 0f) return ShotOutcome.None;
        var representative = first;
        float peak = DamageRegion(first);
        float total = peak;
        bool headshot = first.Region == HitRegion.Head && peak > 0f;
        if (additional != null)
        {
            foreach (var hit in additional)
            {
                float damage = DamageRegion(hit);
                total += damage;
                if (hit.Region == HitRegion.Head && damage > 0f) headshot = true;
                if (damage <= peak) continue;
                peak = damage;
                representative = hit;
            }
        }

        if (total >= CurrentHealth)
        {
            Die(transform.InverseTransformDirection(representative.Direction));
            return ShotOutcome.Kill;
        }

        float previous = CurrentHealth;
        CurrentHealth -= total;
        // 较弱事件只影响数值，省去其局部坐标换算。
        if (total > 0f && total >= strongest.Damage)
        {
            var impact = new InjuryImpact(transform, representative, total, stats);
            if (impact.TakesPriorityOver(strongest)) strongest = impact;
        }
        // 监听者可能同步造成下一次伤害，先锁定这一发自己的扣血结果。
        bool damaged = CurrentHealth < previous;
        NotifyChanged();
        if (!damaged) return ShotOutcome.None;
        return headshot ? ShotOutcome.Headshot : ShotOutcome.Hit;
    }

    // 部位扣原始伤害，总生命扣应用部位倍率后的伤害。
    private float DamageRegion(in BulletImpact hit)
    {
        float value = Mathf.Max(0f, hit.BaseDamage);
        int index = (int)hit.Region;
        damageByRegion[index] = Mathf.Min(stats.Capacity(hit.Region), damageByRegion[index] + value);
        return stats.Damage(value, hit.Region);
    }

    // 首次死亡固定方向并撤销普通受击，回调中再次调用或停用角色也不会丢失死亡。
    internal void Die(Vector3 localDirection)
    {
        if (!IsAuthority || IsDead) return;
        CurrentHealth = 0f;
        IsDead = true;
        DeathDirection = localDirection;
        strongest = default;
        NotifyChanged();
    }

    // 两轮判断间只取最强的单次事件，消费反应不再改动生命。
    internal InjuryImpact TakeImpact()
    {
        var impact = strongest;
        strongest = default;
        return impact;
    }

    // 通知前已完成所有写入，监听者可同步触发下一次伤害。
    private void NotifyChanged()
    {
        foreach (Action listener in listeners)
        {
            try { listener(); }
            catch (Exception error) { Debug.LogException(error, this); }
        }
    }
}
