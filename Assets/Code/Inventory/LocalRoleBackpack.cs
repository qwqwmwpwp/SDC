using RPG4.LoadoutTemplate;
using UnityEngine;

// 本地角色只访问库存会话，背包面板独立订阅角色事件。
[DefaultExecutionOrder(-50), DisallowMultipleComponent]
public sealed class LocalRoleBackpack : MonoBehaviour
{
    [SerializeField] private CharacterEquipment equipment;
    [SerializeField, Min(.1f)] private float interactionDistance = 3f;
    public RoleLoadoutController Role => equipment.Role;
    public bool IsOpen => equipment && Role && Role.IsWindowOpen;

    // 开窗前撤回本帧已经申请的武器动作。
    private void OnEnable()
    {
        if (equipment && Role) Role.WindowOpened += CancelWeaponInput;
    }

    // 将背包占用输入同步给本角色。
    private void CancelWeaponInput() => GetComponent<Player>()?.CancelWeaponInput();

    // 由场景交互提交拾取源，距离和权限只在角色侧校验。
    public bool OpenLoot(LootSource source, Transform anchor, out string error)
    {
        if (isActiveAndEnabled && equipment && Role) return Role.OpenLoot(source, transform, anchor, interactionDistance, out error);
        error = "本地角色装备不可用。";
        return false;
    }

    // 停用角色时结束交互并释放订阅。
    private void OnDisable()
    {
        if (!equipment || !Role) return;
        Role.WindowOpened -= CancelWeaponInput;
        if (IsOpen) Role.SetWindowOpen(false);
    }
}
