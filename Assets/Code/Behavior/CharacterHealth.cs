using System;
using System.Collections.Generic;
using UnityEngine;

// 独立保存本角色尚未结算的影响、总生命和七部位受损。
[DisallowMultipleComponent, DefaultExecutionOrder(-6)]
public sealed class CharacterHealth : MonoBehaviour
{
    [SerializeField] private CharacterCombatStats stats;
    [SerializeField] private int faction = 1;
    private Player character;
    private readonly CharacterEffects pending = new CharacterEffects();
    internal bool IsDead { get; private set; }
    private readonly float[] damageByRegion = new float[(int)HitRegion.Abdomen + 1]; // 按预制体的稀疏部位编号索引。
    internal bool AllowsWeapon => character && character.AllowsWeapon;
    public int Faction => faction;
    public float CurrentHealth { get; private set; }
    public float MaxHealth => stats.maxHealth;
    public event Action Changed;

    // 初始化实例生命，后续停用和启用保留已发生的伤害。
    private void Awake()
    {
        character = GetComponent<Player>();
        if (!stats || !character)
        {
            Debug.LogError("受击角色缺少属性表或角色主控。", this);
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

    // 只在本角色更新开始时结算一次，部位受损即使没有总生命损失也要发布。
    internal void ResolvePending(CharacterInjuries injuries)
    {
        if (!pending.HasHits && !pending.ForcedDeath) return;

        try
        {
            pending.ApplyRegions(damageByRegion, stats);
            CurrentHealth = pending.ForcedDeath ? 0f : Mathf.Max(0f, CurrentHealth - (float)pending.Damage);
            IsDead = CurrentHealth == 0f;
            injuries.Resolve(pending, stats, IsDead);
        }
        finally
        {
            // 避免中途异常重复扣除伤害，通知中新增的请求留给下次更新。
            pending.Clear();
        }

        try { Changed?.Invoke(); }
        catch (Exception error) { Debug.LogException(error, this); }
    }
}
