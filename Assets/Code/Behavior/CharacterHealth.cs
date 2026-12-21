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
    internal bool IsDead { get; private set; }
    internal Vector3 DeathDirection { get; private set; }
    public int Faction => faction;
    public float CurrentHealth { get; private set; }
    public float MaxHealth => stats.maxHealth;
    public event Action Changed;

    internal void SetFaction(int team) => faction = team;

    // 只在初次同步和结算后读取部位值，镜头表现不参与伤害计算。
    internal LifeState Snapshot(uint id) => new LifeState
    {
        Id = id, Health = CurrentHealth, Damage = damageByRegion, Direction = DeathDirection
    };

    // 副本直接采用主机已计算的总生命和七部位损伤，不再应用一次伤害倍率。
    internal void Receive(in LifeState state)
    {
        if (MatchSession.IsServer || state.Damage == null || state.Damage.Length != damageByRegion.Length) return;
        CurrentHealth = state.Health;
        IsDead = state.Health <= 0f;
        DeathDirection = state.Direction;
        Array.Copy(state.Damage, damageByRegion, damageByRegion.Length);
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
    internal void ApplyDamage(in BulletImpact first, List<BulletImpact> additional)
    {
        if (!MatchSession.IsServer || !isActiveAndEnabled || CurrentHealth <= 0f) return;
        var representative = first;
        float peak = DamageRegion(first);
        float total = peak;
        if (additional != null)
        {
            foreach (var hit in additional)
            {
                float damage = DamageRegion(hit);
                total += damage;
                if (damage <= peak) continue;
                peak = damage;
                representative = hit;
            }
        }

        if (total >= CurrentHealth)
        {
            Die(transform.InverseTransformDirection(representative.Direction));
            return;
        }

        CurrentHealth -= total;
        // 较弱事件只影响数值，省去其局部坐标换算。
        if (total > 0f && total >= strongest.Damage)
        {
            var impact = new InjuryImpact(transform, representative, total);
            if (impact.TakesPriorityOver(strongest)) strongest = impact;
        }
        NotifyChanged();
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
        if (!MatchSession.IsServer || IsDead) return;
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
        try { Changed?.Invoke(); }
        catch (Exception error) { Debug.LogException(error, this); }
    }
}
