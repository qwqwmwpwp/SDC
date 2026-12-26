using UnityEngine;

// 标记七个受伤部位，胸沿用原躯干编号，腹部使用新编号。
public enum HitRegion
{
    Chest = 0, Head = 1, LeftArm = 2, RightArm = 3, LeftLeg = 6, RightLeg = 7, Abdomen = 8
}

// 只提供受击部位与所属角色，由子弹查询，不响应身体之间的接触。
[DisallowMultipleComponent]
public sealed class CharacterHurtbox : MonoBehaviour
{
    private CharacterHealth owner;
    [SerializeField] private HitRegion region;
    public CharacterHealth Owner => owner;
    public HitRegion Region => region;

    // 模型资源不持有角色实体，受击区随本机挂载时绑定。
    internal void Bind(CharacterHealth health, HitRegion? part = null)
    {
        owner = health;
        if (part.HasValue) region = part.Value;
    }
}
