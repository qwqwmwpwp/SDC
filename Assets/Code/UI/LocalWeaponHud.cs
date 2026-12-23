using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using SDC.Events;
using UnityEngine;

// 在本机角色帧末提交后，将最终的握持身份、弹药与动作状态投影到常驻 HUD。
[DefaultExecutionOrder(10), DisallowMultipleComponent]
public sealed class LocalWeaponHud : MonoBehaviour
{
    private Player player;
    private LocalRoleBackpack backpack;
    [SerializeField] private WeaponHudView view;
    [SerializeField, Min(0f)] private float slotHintSeconds = 1f;
    private EventSubscription inventoryChanges;
    private ItemId shownWeapon;
    private LoadoutSlotId shownSlot;
    private LoadoutSlotId? pendingSlot;
    private (int rounds, bool chambered) shownAmmo;
    private bool visible, equipmentDirty, hintVisible;
    private double hintEnds;

    // HUD 留在场景中，角色退场时必须先解除旧库存订阅。
    internal void Bind(Player owner)
    {
        enabled = false;
        player = owner;
        backpack = owner ? owner.GetComponent<LocalRoleBackpack>() : null;
        enabled = owner;
    }

    // 订阅本机库存提交，首次可见帧从实际库存同步。
    private void OnEnable()
    {
        if (!player) { enabled = false; return; }
        if (!player.TryGetComponent(out CharacterEquipment equipment) || !equipment.Role || !backpack || !view)
        {
            Debug.LogError("武器 HUD 缺少本机玩家、装备、背包或视图引用。", this);
            enabled = false;
            return;
        }
        inventoryChanges = EventBus.Global.Subscribe<LoadoutCommitRecord>(
            LoadoutChannels.Committed, equipment.Role, this, OnCommitted);
        view.SetVisible(false);
    }

    // 普通单发不改变装备槽和备用匣。余弹另按预测与回执后的实际读数刷新。
    private void OnCommitted(LoadoutCommitRecord commit) =>
        equipmentDirty |= commit.Key.Channel != LoadoutOperationChannel.FirearmShot;

    // 在实际开火与背包更新之后读取当前枪械，按需刷新静态数据和动态进度。
    private void LateUpdate()
    {
        var combat = player && player.isActiveAndEnabled && !player.IsDead ? player.Combat : null;
        var status = combat != null && backpack && !backpack.IsOpen ? combat.Status : default;
        if (!status.TryReadAmmo(out var ammo, out var pending))
        {
            if (visible) Hide();
            return;
        }

        if (!visible || equipmentDirty || shownWeapon != status.WeaponId || pendingSlot != pending)
        {
            var item = status.ReadEquipped(out var slot);
            if (item == null)
            {
                Hide();
                return;
            }
            bool switched = shownWeapon != status.WeaponId || shownSlot != slot;
            // 选择提示立即响应，弹药和武器模型始终显示已确认的装备。
            if (visible && (switched || pendingSlot != pending)) hintEnds = Time.unscaledTimeAsDouble + slotHintSeconds;
            if (!visible || switched || equipmentDirty) view.SetWeapon(item, status.CountSpareMagazines());
            shownWeapon = status.WeaponId;
            shownSlot = slot;
            pendingSlot = pending;
            hintVisible = pendingSlot.HasValue || Time.unscaledTimeAsDouble < hintEnds;
            view.SetSlotStrip(hintVisible, pendingSlot ?? shownSlot);
            equipmentDirty = false;
        }
        if (!visible || shownAmmo != ammo)
        {
            view.SetAmmo(ammo.rounds, ammo.chambered);
            shownAmmo = ammo;
        }
        if (hintVisible && !pendingSlot.HasValue && Time.unscaledTimeAsDouble >= hintEnds)
        {
            hintVisible = false;
            view.SetSlotStrip(false, shownSlot);
        }
        view.SetReload(status.Reloading, status.ReloadPhase);
        if (!visible) view.SetVisible(true);
        visible = true;
    }

    // 关闭显示并清除短暂提示，恢复时从库存完整重读。
    private void Hide()
    {
        visible = hintVisible = false;
        pendingSlot = null;
        hintEnds = 0;
        view.SetVisible(false);
    }

    // 释放当前角色的通知并恢复隐藏状态。
    private void OnDisable()
    {
        inventoryChanges.Dispose();
        if (view) Hide();
    }
}
