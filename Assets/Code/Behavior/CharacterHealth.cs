using System;
using System.Collections.Generic;
using UnityEngine;

// 维护角色实例的总生命和七部位受损，每次发射提交后通知视图。
[DisallowMultipleComponent, DefaultExecutionOrder(-6)]
public sealed class CharacterHealth : MonoBehaviour
{
    [SerializeField] private CharacterCombatStats stats;
    [SerializeField] private int faction = 1;
    private Player character;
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
        CurrentHealth = character.IsDead ? 0f : stats.maxHealth;
    }

    // 读取部位的剩余完好度和上限，局部受损独立于总生命。
    public float GetIntegrity(HitRegion region, out float capacity)
    {
        capacity = stats.Capacity(region);
        return capacity - damageByRegion[(int)region];
    }

    // 先记录全部弹丸，再一次扣血、裁定动作并发布完整的健康状态。
    internal void Receive(in BulletImpact first, List<BulletImpact> additional)
    {
        if (!isActiveAndEnabled || CurrentHealth <= 0f || character.IsDead) return;

        BulletImpact strongest = first;
        float peak = RecordImpact(first);
        float total = peak;
        if (additional != null)
        {
            foreach (var hit in additional)
            {
                float damage = RecordImpact(hit);
                total += damage;
                if (damage <= peak) continue;
                strongest = hit;
                peak = damage;
            }
        }

        CurrentHealth = Mathf.Max(0f, CurrentHealth - total);
        if (CurrentHealth == 0f) character.Die(strongest.Direction);
        else if (total > 0f) character.ReceiveInjury(total, strongest, stats);
        Changed?.Invoke();
    }

    // 将基础伤害累计至命中部位，并返回与部位容量独立的总生命伤害。
    private float RecordImpact(in BulletImpact hit)
    {
        int index = (int)hit.Region;
        float damage = Mathf.Max(0f, hit.BaseDamage);
        damageByRegion[index] = Mathf.Min(stats.Capacity(hit.Region), damageByRegion[index] + damage);
        return stats.Damage(damage, hit.Region);
    }

    // 外部死亡只清空生命，弹丸已扣至零时由该次结算统一通知。
    internal void MarkDead()
    {
        if (CurrentHealth <= 0f) return;
        CurrentHealth = 0f;
        Changed?.Invoke();
    }
}
