using System;
using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.Combat;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 将选中物品的动作状态、库存事务与角色的手持模型绑定在同一身份上。
[DefaultExecutionOrder(-51), DisallowMultipleComponent]
public sealed class CharacterEquipment : MonoBehaviour
{
    [SerializeField] private RoleLoadoutController role;
    [SerializeField] private CharacterWeaponMount mount;
    private ItemId shown;
    private WeaponView sourceView;
    private bool started;
    private bool syncing;
    private bool syncRequested;
    private CharacterFirearmInventory firearmInventory;
    private readonly Dictionary<ItemId, FirearmActionState> coolingWeapons = new Dictionary<ItemId, FirearmActionState>();
    private readonly List<ItemId> expired = new List<ItemId>();
    public RoleLoadoutController Role => role;
    public WeaponActionState CurrentWeapon { get; private set; }
    public event Action WeaponChanged;

    // 向本角色装备数据端提交选槽请求，沿用装备事务的校验与失败原因。
    internal bool TrySelectWeapon(LoadoutSlotId slot, out string error)
    {
        if (isActiveAndEnabled && role && role.isActiveAndEnabled)
            return role.TrySelectWeapon(slot, out error);
        error = "角色装备未启用。";
        return false;
    }

    // 检查本角色的装备接线并绑定枪械库存操作。
    private void Awake()
    {
        if (!role || !mount || !mount.HasHandTargets)
        {
            Debug.LogError("角色装备缺少库存或角色挂点。", this);
            enabled = false;
            return;
        }
        firearmInventory = new CharacterFirearmInventory(role);
    }

    // 从初始化后的装备数据建立首帧手持模型。
    private void Start()
    {
        if (!role.EnsureInitialized(out string error)) { Debug.LogError(error, this); return; }
        started = true;
        SyncWeapon();
    }

    // 订阅装备事务并恢复已有手持模型。
    private void OnEnable()
    {
        role.Committed += OnCommit;
        if (started) SyncWeapon();
    }

    // 仅处理可能改变手持身份或装备结构的事务。
    private void OnCommit(LoadoutCommitRecord commit)
    {
        if (started && role.AffectsEquippedWeapon(commit)) SyncWeapon();
    }

    // 合并换装和启停回调中的同步请求，每次重新从角色库存读取最新身份。
    private void SyncWeapon()
    {
        syncRequested = true;
        if (syncing) return;
        syncing = true;
        try
        {
            while (syncRequested)
            {
                syncRequested = false;
                ApplyWeapon(isActiveAndEnabled ? role.CurrentWeaponEntry() : null);
            }
        }
        finally { syncing = false; }
    }

    // 重绑同身份的工作副本，只在换装时替换动作状态与模型。
    private void ApplyWeapon(ItemDisplayData entry)
    {
        RuntimeItem item = entry?.RuntimeItem;
        if (item == null) { ClearWeapon(); return; }
        if (shown == item.ItemId && mount.Equipped)
        {
            CurrentWeapon?.Rebind(item);
            if (sourceView) sourceView.ApplyItemState(item);
            return;
        }
        ClearWeapon();
        if (syncRequested || !isActiveAndEnabled) return;
        EquipmentFragment definition = item.GetFragment<EquipmentFragment>();
        GameObject prefab = entry.HeldPrefab;
        if (!prefab && role.ManifestCatalog && role.ManifestCatalog.TryGet(item.ItemType, out ItemManifest manifest))
            prefab = manifest.HeldPrefab;
        if (!prefab) prefab = definition.EquipPrefab;
        var grips = prefab ? prefab.GetComponent<WeaponGrips>() : null;
        if (!grips || (item.WeaponState != null && (!grips.ShotView || !grips.ShotView.BaseMuzzle || !grips.AimAxis))
            || !mount.TryEquip(grips))
        {
            Debug.LogError("手持物品缺少可用的模型、视图或握点：" + entry.DefinitionId, this);
            return;
        }
        sourceView = mount.Equipped.ShotView;
        if (sourceView && item.WeaponState != null) sourceView.Bind(item);
        shown = item.ItemId;
        CurrentWeapon = BindAction(item, definition);
    }

    // 按物品身份恢复射击冷却，首次装备时按定义创建独立的动作实例。
    private WeaponActionState BindAction(RuntimeItem item, EquipmentFragment definition)
    {
        double now = Time.timeAsDouble;
        expired.Clear();
        foreach (var pair in coolingWeapons)
            if (!pair.Value.NeedsRetention(now)) expired.Add(pair.Key);
        foreach (ItemId id in expired) coolingWeapons.Remove(id);
        if (coolingWeapons.TryGetValue(item.ItemId, out FirearmActionState retained))
        {
            coolingWeapons.Remove(item.ItemId);
            retained.Rebind(item);
            return retained;
        }
        switch (definition.HeldWeaponKind)
        {
            case HeldWeaponKind.Firearm:
                return new FirearmActionState(item, firearmInventory, definition.RaiseWhenFiring);
            default:
                throw new InvalidOperationException("未实现的手持行为：" + definition.HeldWeaponKind);
        }
    }

    // 在角色完成本帧瞄准与握姿后，提交仍属于当前手持武器的待发动作。
    internal bool TryCommitShot(int frame, out WeaponShot shot)
    {
        shot = default;
        return isActiveAndEnabled && CurrentWeapon != null && CurrentWeapon.ItemId == shown
            && CurrentWeapon.TryCommitShot(frame, out shot);
    }

    // 先撤销手持身份，由角色结束已进入的行为，再释放旧动作可能引用的模型。
    private void ClearWeapon()
    {
        WeaponActionState previous = CurrentWeapon;
        bool wasEquipped = shown.IsValid;
        CurrentWeapon = null;
        shown = ItemId.None;
        if (wasEquipped) WeaponChanged?.Invoke();
        if (previous is FirearmActionState firearm && firearm.NeedsRetention(Time.timeAsDouble))
            coolingWeapons[firearm.ItemId] = firearm;
        if (sourceView) sourceView.Unbind();
        sourceView = null;
        if (mount && mount.Equipped) mount.Unequip();
    }

    // 角色停用时释放显示资源，装备数据仍由数据端持有。
    private void OnDisable()
    {
        if (role) role.Committed -= OnCommit;
        SyncWeapon();
    }
}
