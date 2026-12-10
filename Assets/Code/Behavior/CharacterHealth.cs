using UnityEngine;

// 维护角色自己的阵营和生命，同一发射对本角色只裁定一次受伤反应。
[DisallowMultipleComponent, DefaultExecutionOrder(-6)]
public sealed class CharacterHealth : MonoBehaviour
{
    [SerializeField] private CharacterCombatStats stats;
    [SerializeField] private int faction = 1;
    private Player character;
    internal bool AllowsWeapon => character && character.AllowsWeapon;
    public int Faction => faction;
    public float CurrentHealth { get; private set; }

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

    // 在分部位汇总之前读取本角色的受伤倍率。
    internal float DamageFor(in BulletImpact impact) =>
        isActiveAndEnabled && stats && CurrentHealth > 0f ? stats.Damage(impact.BaseDamage, impact.Region) : 0f;

    // 一次扣除本发所有弹丸的实际伤害，以最重的部位作为本次反馈来源。
    internal void Receive(float damage, in BulletImpact impact)
    {
        if (!isActiveAndEnabled || damage <= 0f || CurrentHealth <= 0f || character.IsDead)
            return;

        CurrentHealth = Mathf.Max(0f, CurrentHealth - damage);
        if (CurrentHealth == 0f)
        {
            character.Die(impact.Direction);
            return;
        }

        character.ReceiveInjury(damage, impact, stats);
    }

    // 外部宣告死亡时同步清空生命。
    internal void MarkDead() => CurrentHealth = 0f;
}
