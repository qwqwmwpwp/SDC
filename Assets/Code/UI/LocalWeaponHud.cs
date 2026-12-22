using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using SDC.Events;
using UnityEngine;

// 在本机角色帧末提交后，将最终的握持身份、弹药与动作状态投影到常驻 HUD。
[DefaultExecutionOrder(10), DisallowMultipleComponent]
public sealed class LocalWeaponHud : MonoBehaviour
{
    private Player player;
    private CharacterEquipment equipment;
    private LocalRoleBackpack backpack;
    [SerializeField] private WeaponHudView view;
    [SerializeField, Min(0f)] private float slotHintSeconds = 1f;
    private RoleLoadoutController role;
    private EventSubscription inventoryChanges;
    private ItemId shownWeapon;
    private LoadoutSlotId shownSlot;
    private int spareMagazines, pendingShots;
    private bool visible, inventoryDirty, reservesDirty, hintVisible;
    private double hintEnds;

    // HUD 留在场景中，角色退场时必须先解除旧库存订阅。
    internal void Bind(Player owner)
    {
        enabled = false;
        player = owner;
        equipment = owner ? owner.GetComponent<CharacterEquipment>() : null;
        backpack = owner ? owner.GetComponent<LocalRoleBackpack>() : null;
        enabled = owner;
    }

    // 订阅本机库存提交，首次可见帧从实际库存同步。
    private void OnEnable()
    {
        if (!player) { enabled = false; return; }
        if (!equipment || !equipment.Role || !backpack || !view)
        {
            Debug.LogError("武器 HUD 缺少本机玩家、装备、背包或视图引用。", this);
            enabled = false;
            return;
        }
        role = equipment.Role;
        inventoryChanges = EventBus.Global.Subscribe<LoadoutCommitRecord>(LoadoutChannels.Committed, role, this, OnCommitted);
        view.SetVisible(false);
    }

    // 合并同帧通知，普通单发只消耗枪上的弹药。
    private void OnCommitted(LoadoutCommitRecord commit)
    {
        inventoryDirty = true;
        reservesDirty |= commit.Key.Channel != LoadoutOperationChannel.FirearmShot;
    }

    // 在实际开火与背包更新之后读取当前枪械，按需刷新静态数据和动态进度。
    private void LateUpdate()
    {
        if (!player || !player.isActiveAndEnabled || player.IsDead || !backpack || backpack.IsOpen ||
            !role || !role.isActiveAndEnabled || !equipment || equipment.CurrentWeapon is not FirearmActionState gun)
        {
            if (visible) Hide();
            return;
        }

        int pending = equipment.FirearmInventory.PendingShots(gun.Item);
        if (!visible || inventoryDirty || shownWeapon != gun.ItemId || pendingShots != pending)
        {
            ItemDisplayData item = role.CurrentWeaponEntry(out LoadoutSlotId slot);
            if (item?.RuntimeItem?.ItemId != gun.ItemId)
            {
                Hide();
                return;
            }
            bool switched = shownWeapon != gun.ItemId || shownSlot != slot;
            if (visible && switched) hintEnds = Time.unscaledTimeAsDouble + slotHintSeconds;
            if (!visible || switched || reservesDirty)
            {
                spareMagazines = equipment.CountSpareMagazines();
                view.SetWeapon(item);
            }
            shownWeapon = gun.ItemId;
            shownSlot = slot;
            pendingShots = pending;
            // 预测射击优先消耗膛弹，弹匣里还有下一发时立即补膛。
            WeaponItemState state = gun.Item.WeaponState;
            int rounds = state.Magazine?.MagazineState?.RoundCount ?? 0;
            bool chambered = !state.ChamberAmmo.IsEmpty && pending <= rounds;
            view.SetAmmo(Mathf.Max(0, rounds - pending), chambered, spareMagazines);
            hintVisible = Time.unscaledTimeAsDouble < hintEnds;
            view.SetSlotStrip(hintVisible, shownSlot);
            inventoryDirty = reservesDirty = false;
        }
        if (hintVisible && Time.unscaledTimeAsDouble >= hintEnds)
        {
            hintVisible = false;
            view.SetSlotStrip(false, shownSlot);
        }
        view.SetReload(gun.Reloading, gun.ReloadPhase);
        if (!visible) view.SetVisible(true);
        visible = true;
    }

    // 关闭显示并清除短暂提示，恢复时从库存完整重读。
    private void Hide()
    {
        visible = hintVisible = false;
        hintEnds = 0;
        view.SetVisible(false);
    }

    // 释放当前角色的通知并恢复隐藏状态。
    private void OnDisable()
    {
        inventoryChanges.Dispose();
        role = null;
        if (view) Hide();
    }
}
