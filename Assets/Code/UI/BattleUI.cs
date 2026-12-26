using RPG4.LoadoutTemplate;
using UnityEngine;

// 每张地图只有一个本机界面。HUD 和背包分别使用自己的画布，随本机角色一起接入或退出。
[DisallowMultipleComponent]
internal sealed class BattleUI : MonoBehaviour
{
    [SerializeField] private LocalHealthHud healthHud;
    [SerializeField] private LocalWeaponHud weaponHud;
    [SerializeField] private LoadoutWindowUI backpack;
    [SerializeField] private LoadoutCharacterPreview preview;
    [SerializeField] private CharacterHealthPanel healthPanel;
    [SerializeField] private RaidHud raid;

    internal bool IsConfigured => isActiveAndEnabled && healthHud && weaponHud && backpack && preview &&
        healthPanel && raid != null && raid.Configured;

    internal void StartRaid(Battlefield field) => raid.Bind(field);
    internal void UpdateRaid(RaidStatus status) => raid.Receive(status);
    internal void HideRaid() => raid.Hide();
    private void LateUpdate() => raid?.Draw();

    internal void Bind(Player owner)
    {
        // 旧路由仍有效时先关窗，释放拖动、回执和光标，再解除上一位角色的订阅。
        if (backpack.IsOpen) backpack.Close();
        backpack.gameObject.SetActive(false);
        healthHud.Bind(owner);
        weaponHud.Bind(owner);
        healthPanel.Bind(owner);
        preview.Bind(owner);

        // 窗口一启用就会查询当前快照，必须先使用操作者的实际库存地址。
        backpack.ConfigureBattle(owner ? owner.gameObject : null);
        if (owner) backpack.gameObject.SetActive(true);
    }

    // 拖动中的 Esc 只取消本次操作，兼容拖动控制器已在同帧处理过 Esc 的情况。
    internal bool TryCloseBackpack(bool escape)
    {
        if (!backpack.IsOpen) return false;
        if (!escape || !backpack.ConsumesEscape) backpack.Close();
        return true;
    }
}
