using UnityEngine;
using UnityEngine.Serialization;

// 配置角色模板的总生命、部位容量、生命伤害倍率和受击反应门槛。
[CreateAssetMenu(menuName = "SDC/角色战斗属性")]
public sealed class CharacterCombatStats : ScriptableObject
{
    [Min(1f)] public float maxHealth = 100f;
    [Min(1f)] public float headCapacity = 40f;
    [Min(1f)] public float chestCapacity = 85f;
    [Min(1f)] public float abdomenCapacity = 70f;
    [Min(1f)] public float armCapacity = 60f;
    [Min(1f)] public float legCapacity = 65f;
    [Min(0f)] public float torso = 1f;
    [Min(0f)] public float head = 2f;
    [FormerlySerializedAs("armsAndHands"), Min(0f)] public float arms = 0.65f;
    [FormerlySerializedAs("legsAndFeet"), Min(0f)] public float legs = 0.8f;
    [Min(0f)] public float staggerDamage = 30f;
    [Min(0f)] public float staggerSeconds = 0.25f;

    [Min(0f)] public float knockdownDamage = 40f;
    [Min(0f)] public float groundedSeconds = 1.2f;

    // 配置击倒门槛必须高于硬直，以保留可单独调节的两档反应。
    private void OnValidate() => knockdownDamage = Mathf.Max(staggerDamage + 0.01f, knockdownDamage);

    // 单次结算只决定一次控制效果。无效的击倒门槛不影响独立的硬直判定。
    internal InjuryControl ClassifyImpact(float damage)
    {
        if (damage <= 0f) return InjuryControl.None;
        if (knockdownDamage > staggerDamage && damage >= knockdownDamage) return InjuryControl.Knockdown;
        return damage >= staggerDamage && staggerSeconds > 0f ? InjuryControl.Stagger : InjuryControl.None;
    }

    // 读取单个部位的受损上限，同类左右肢体共用配置。
    internal float Capacity(HitRegion region) => region switch
    {
        HitRegion.Head => headCapacity,
        HitRegion.Chest => chestCapacity,
        HitRegion.Abdomen => abdomenCapacity,
        HitRegion.LeftArm or HitRegion.RightArm => armCapacity,
        HitRegion.LeftLeg or HitRegion.RightLeg => legCapacity,
        _ => throw new System.ArgumentOutOfRangeException(nameof(region))
    };

    // 按命中部位把弹丸的基础伤害换算为总生命伤害。
    internal float Damage(float baseDamage, HitRegion region)
    {
        float multiplier;
        switch (region)
        {
            case HitRegion.Head: multiplier = head; break;
            case HitRegion.LeftArm:
            case HitRegion.RightArm: multiplier = arms; break;
            case HitRegion.LeftLeg:
            case HitRegion.RightLeg: multiplier = legs; break;
            default: multiplier = torso; break;
        }
        return Mathf.Max(0f, baseDamage * multiplier);
    }
}
