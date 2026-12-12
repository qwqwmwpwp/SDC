using System;
using System.Collections.Generic;
using UnityEngine;

// 冻结本次结算对身体反应有意义的结果，不向外暴露可变的累计区。
internal readonly struct HealthChange
{
    internal readonly InjuryImpact Strongest;
    internal readonly CharacterCombatStats Stats;
    internal readonly bool Dead, Forced;

    // 总生命决定死亡，最强事件独立决定非致死反应。
    internal HealthChange(CharacterEffects effects, CharacterCombatStats stats, bool dead)
    {
        Strongest = effects.Strongest;
        Stats = stats;
        Dead = dead;
        Forced = effects.ForcedDeath;
    }
}

// 独立保存本角色尚未结算的影响、总生命和七部位受损。
[DisallowMultipleComponent, DefaultExecutionOrder(-6)]
public sealed class CharacterHealth : MonoBehaviour
{
    [SerializeField] private CharacterCombatStats stats;
    [SerializeField] private int faction = 1;
    private readonly CharacterEffects pending = new CharacterEffects();
    internal bool DeathRequested => pending.ForcedDeath;
    internal bool IsDead { get; private set; }
    private readonly float[] damageByRegion = new float[(int)HitRegion.Abdomen + 1]; // 按预制体的稀疏部位编号索引。
    public int Faction => faction;
    public float CurrentHealth { get; private set; }
    public float MaxHealth => stats.maxHealth;
    public event Action Changed;

    // 初始化实例生命，后续停用和启用保留已发生的伤害。
    private void Awake()
    {
        if (!stats)
        {
            Debug.LogError("受击角色缺少属性表。", this);
            enabled = false;
            return;
        }
        CurrentHealth = IsDead ? 0f : stats.maxHealth;
    }

    // 读取部位的剩余完好度和上限，局部受损独立于总生命。
    public float GetIntegrity(HitRegion region, out float capacity)
    {
        capacity = stats.Capacity(region);
        return capacity - damageByRegion[(int)region];
    }

    // 先把整个事件写入待结算区，本轮生命值和行为保持不变。
    internal void RecordHit(in BulletImpact first, List<BulletImpact> additional)
    {
        if (!isActiveAndEnabled || IsDead || CurrentHealth <= 0f) return;
        pending.Record(transform, stats, first, additional);
    }

    // 即使角色暂时停用，也保留主动死亡请求直到它再次更新。
    internal void RequestDeath()
    {
        if (IsDead) return;
        pending.RequestDeath();
    }

    // 全部角色完成操作后结算一次，清空累计区后才允许通知中的新伤害入队。
    internal bool TryResolve(out HealthChange change)
    {
        change = default;
        if (!pending.HasHits && !pending.ForcedDeath) return false;
        try
        {
            pending.ApplyRegions(damageByRegion, stats);
            CurrentHealth = pending.ForcedDeath ? 0f : Mathf.Max(0f, CurrentHealth - (float)pending.Damage);
            IsDead = CurrentHealth == 0f;
            change = new HealthChange(pending, stats, IsDead);
            return true;
        }
        finally { pending.Clear(); }
    }

    // 伤情已登记后再通知界面，避免停用回调使死亡请求丢失。
    internal void PublishChange()
    {
        try { Changed?.Invoke(); }
        catch (Exception error) { Debug.LogException(error, this); }
    }
}
