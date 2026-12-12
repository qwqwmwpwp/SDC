using UnityEngine;
using RPG4.Backpack.Equipment;

// 向角色行为提供本帧采集的持续输入。
public sealed class CharacterCommand
{
    private CharacterInputFrame current;

    public Vector3 MoveDirection => current.MoveDirection;
    public Vector3 ViewForward => current.ViewForward;
    public bool WantsAim => current.WantsAim;
    public bool WantsWalk => current.WantsWalk;
    internal WeaponActionInput WeaponInput => new WeaponActionInput(
        current.FirePressed, current.FireHeld, current.ReloadPressed, current.WithdrawFire);

    // 在所有管线登记完毕后发布本帧输入。
    public void Apply(CharacterInputFrame frame) => current = frame;

    // 即刻撤回战斗输入，保留下半身继续使用的移动信息。
    public void CancelWeaponInput()
    {
        current.FirePressed = current.FireHeld = current.ReloadPressed = current.WantsAim = false;
    }

    // 角色停用时清空输入。
    public void Clear() => current = default;
}
