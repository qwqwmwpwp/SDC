using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutContracts;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 在本机角色帧末提交后，将最终的握持身份、弹药与动作状态投影到常驻 HUD。
[DefaultExecutionOrder(10), DisallowMultipleComponent]
public sealed class LocalWeaponHud : MonoBehaviour
{
    [SerializeField] private Player player;
    [SerializeField] private CharacterEquipment equipment;
    [SerializeField] private LocalRoleBackpack backpack;
    [SerializeField] private WeaponHudView view;
    [SerializeField, Min(0f)] private float slotHintSeconds = 1f;
    private RoleLoadoutController role;
    private ItemId shownWeapon;
    private LoadoutSlotId shownSlot;
    private int spareMagazines;
    private bool visible, inventoryDirty, reservesDirty, hintVisible;
    private double hintEnds;

    // 订阅本机库存提交，首次可见帧从实际库存同步。
    private void OnEnable()
    {
        if (!player || !equipment || !equipment.Role || !backpack || !view)
        {
            Debug.LogError("武器 HUD 缺少本机玩家、装备、背包或视图引用。", this);
            enabled = false;
            return;
        }
        role = equipment.Role;
        role.Committed += OnCommitted;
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

        if (!visible || inventoryDirty || shownWeapon != gun.ItemId)
        {
            ItemDisplayData item = role.CurrentWeaponEntry(out LoadoutSlotId slot);
            if (item?.RuntimeItem?.ItemId != gun.ItemId)
            {
                Hide();
                return;
            }
            bool switched = shownWeapon != gun.ItemId || shownSlot != slot;
            if (visible && switched) hintEnds = Time.unscaledTimeAsDouble + slotHintSeconds;
            if (!visible || switched || reservesDirty) spareMagazines = equipment.CountSpareMagazines();
            if (!visible || switched || reservesDirty) view.SetWeapon(item);
            shownWeapon = gun.ItemId;
            shownSlot = slot;
            WeaponHudSnapshot snapshot = ReadSnapshot(gun, item);
            view.SetAmmo(snapshot.MagazineRounds, snapshot.ChamberCount > 0, snapshot.NonEmptyCompatibleMagazineCount);
            view.SetSlotStrip(Time.unscaledTimeAsDouble < hintEnds, shownSlot);
            hintVisible = Time.unscaledTimeAsDouble < hintEnds;
            inventoryDirty = reservesDirty = false;
        }
        if (hintVisible && Time.unscaledTimeAsDouble >= hintEnds)
        {
            hintVisible = false;
            view.SetSlotStrip(false, shownSlot);
        }
        bool reloading = gun.ReloadStage is WeaponReloadStage.Started or WeaponReloadStage.MagazineCommitted or WeaponReloadStage.Chambered;
        view.SetReload(reloading, gun.ReloadPhase);
        if (!visible) view.SetVisible(true);
        visible = true;
    }

    // 从同一手持实例构造库存提交后的显示快照，换弹插值由动作实例维护。
    private WeaponHudSnapshot ReadSnapshot(FirearmActionState gun, ItemDisplayData entry)
    {
        WeaponItemState state = gun.Item.WeaponState;
        MagazineItemState magazine = state.Magazine?.MagazineState;
        var item = new WeaponUiItem(gun.ItemId, entry.Name, entry.Icon);
        var stage = gun.ReloadStage switch
        {
            WeaponReloadStage.Started => WeaponUiActionStage.Started,
            WeaponReloadStage.MagazineCommitted => WeaponUiActionStage.MagazineCommitted,
            WeaponReloadStage.Chambered => WeaponUiActionStage.Chambered,
            WeaponReloadStage.Completed => WeaponUiActionStage.Completed,
            _ => WeaponUiActionStage.None
        };
        return new WeaponHudSnapshot(item, state.ChamberAmmo.IsEmpty ? 0 : 1, magazine?.RoundCount ?? 0,
            magazine?.Capacity ?? 0, state.Durability, state.Definition.MaxDurability, stage,
            gun.ReloadStartedAt, state.Definition.ReloadDuration, spareMagazines);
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
        if (role) role.Committed -= OnCommitted;
        if (view) Hide();
    }
}
