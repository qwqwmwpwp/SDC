using UnityEngine;
using UnityEngine.Serialization;

// 配置一个角色模板的生命、受击部位倍率和重受击条件。
[CreateAssetMenu(menuName = "SDC/角色战斗属性")]
public sealed class CharacterCombatStats : ScriptableObject
{
    [Min(1f)] public float maxHealth = 100f;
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

    // 按部位将子弹携带的基础伤害换算为这一颗实际造成的伤害。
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
