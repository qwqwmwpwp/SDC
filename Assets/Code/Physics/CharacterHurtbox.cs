using UnityEngine;

// 标记头、躯干与左右臂腿，沿用预制体已序列化的部位编号。
public enum HitRegion
{
    Torso = 0, Head = 1, LeftArm = 2, RightArm = 3, LeftLeg = 6, RightLeg = 7
}

// 只提供受击部位与所属角色，由子弹查询，不响应身体之间的接触。
[DisallowMultipleComponent]
public sealed class CharacterHurtbox : MonoBehaviour
{
    [SerializeField] private CharacterHealth owner;
    [SerializeField] private HitRegion region;
    public CharacterHealth Owner => owner;
    public HitRegion Region => region;
}
