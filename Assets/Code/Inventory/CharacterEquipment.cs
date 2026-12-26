using System;
using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using SDC.Events;
using UnityEngine;

// 手持身份与冷却跟随库存。挂点随本机视距装卸，不能改变射击和换弹资格。
[DefaultExecutionOrder(-51), DisallowMultipleComponent]
public sealed class CharacterEquipment : MonoBehaviour
{
    [SerializeField] private RoleLoadoutController role;
    private CharacterWeaponMount mount;
    private bool syncing;
    private bool syncRequested;
    private EventSubscription inventoryChanges;
    internal CharacterFirearmInventory FirearmInventory { get; private set; }
    private readonly Dictionary<ItemId, FirearmRuntime> coolingWeapons = new Dictionary<ItemId, FirearmRuntime>();
    private readonly List<ItemId> expired = new List<ItemId>();
    public RoleLoadoutController Role => role;
    // 角色当前武器槽只暴露实际手持的枪械实例。空手时为 null，同一物品重绑定时保留实例。
    public FirearmRuntime CurrentWeapon { get; private set; }
    public event Action WeaponChanged;

    // 检查本角色的装备接线并绑定枪械库存操作。
    private void Awake()
    {
        if (!role)
        {
            Debug.LogError("角色装备缺少库存。", this);
            enabled = false;
            return;
        }
        FirearmInventory = new CharacterFirearmInventory(role);
    }

    // 只替换显示。即使同一帧先卸载再进入视距，也不能触发换枪回调。
    internal void BindMount(CharacterWeaponMount value)
    {
        if (ReferenceEquals(mount, value)) return;
        ReleaseModel();
        mount = value;
        if (mount && CurrentWeapon != null && isActiveAndEnabled) ShowModel(role.CurrentWeaponEntry());
    }

    // 先收库存的首批在放行时立即装备，后收库存的副本由首次提交补齐手持。
    private void OnEnable()
    {
        inventoryChanges = EventBus.Global.Subscribe<LoadoutCommitRecord>(LoadoutChannels.Committed, role, this, OnCommit);
        if (role.EnsureInitialized(out _)) SyncWeapon();
    }

    // 仅处理可能改变手持身份或装备结构的事务。
    private void OnCommit(LoadoutCommitRecord commit)
    {
        if (CurrentWeapon == null || role.AffectsEquippedWeapon(commit)) SyncWeapon();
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

    // 重绑同身份的工作副本，只在换装时替换枪械。表现缺失不影响权威库存。
    private void ApplyWeapon(ItemDisplayData entry)
    {
        RuntimeItem item = entry?.RuntimeItem;
        if (item == null) { ClearWeapon(); return; }
        if (CurrentWeapon?.ItemId == item.ItemId)
        {
            CurrentWeapon.Rebind(item);
            if (mount && mount.Equipped && mount.Equipped.ShotView)
                mount.Equipped.ShotView.ApplyItemState(item);
            return;
        }
        ClearWeapon();
        if (syncRequested || !isActiveAndEnabled) return;
        CurrentWeapon = BindFirearm(item, item.GetFragment<EquipmentFragment>());
        if (mount) ShowModel(entry);
    }

    private void ShowModel(ItemDisplayData entry)
    {
        RuntimeItem item = entry?.RuntimeItem;
        if (item == null || CurrentWeapon?.ItemId != item.ItemId) return;
        var grips = ResolveGrips(role, entry);
        if (!grips || !grips.ShotView || !grips.ShotView.BaseMuzzle || !grips.AimAxis || !mount.TryEquip(grips))
        {
            Debug.LogError("手持物品缺少可用的模型、视图或握点：" + entry.DefinitionId, this);
            return;
        }
        mount.Equipped.ShotView.Bind(item);
    }

    private void ReleaseModel()
    {
        if (!mount || !mount.Equipped) return;
        if (mount.Equipped.ShotView) mount.Equipped.ShotView.Unbind();
        mount.Unequip();
    }

    // 战场和背包展示按同一优先级选模型，预览不接管手持实例。
    internal static WeaponGrips ResolveGrips(RoleLoadoutController role, ItemDisplayData entry)
    {
        var item = entry?.RuntimeItem;
        if (item == null) return null;
        GameObject prefab = entry.HeldModel.Load();
        if (!prefab && role.ManifestCatalog && role.ManifestCatalog.TryGet(item.ItemType, out ItemManifest manifest))
            prefab = manifest.HeldModel.Load();
        if (!prefab) prefab = item.GetFragment<EquipmentFragment>()?.EquipModel.Load();
        return prefab ? prefab.GetComponent<WeaponGrips>() : null;
    }

    // 实体回收前只保留未到期的武器时钟，按原战场绝对时间继续计时。
    internal List<FirearmRuntime> CaptureCooldowns()
    {
        double now = Time.timeAsDouble;
        List<FirearmRuntime> clocks = null;
        if (CurrentWeapon?.NeedsRetention(now) == true) clocks = new List<FirearmRuntime> { CurrentWeapon };
        foreach (var weapon in coolingWeapons.Values)
            if (weapon.NeedsRetention(now)) (clocks ??= new List<FirearmRuntime>()).Add(weapon);
        return clocks;
    }

    // 在 OnEnable 装备前接回时钟，当前手持槽也通过 BindFirearm 恢复。
    internal void ResumeCooldowns(List<FirearmRuntime> clocks)
    {
        if (clocks == null) return;
        foreach (var weapon in clocks)
            if (weapon.NeedsRetention(Time.timeAsDouble)) coolingWeapons[weapon.ItemId] = weapon;
    }

    // 按物品身份恢复射击冷却，首次装备时按定义创建独立的枪械实例。
    private FirearmRuntime BindFirearm(RuntimeItem item, EquipmentFragment definition)
    {
        double now = Time.timeAsDouble;
        expired.Clear();
        foreach (var pair in coolingWeapons)
            if (!pair.Value.NeedsRetention(now)) expired.Add(pair.Key);
        foreach (ItemId id in expired) coolingWeapons.Remove(id);
        if (coolingWeapons.TryGetValue(item.ItemId, out FirearmRuntime retained))
        {
            coolingWeapons.Remove(item.ItemId);
            retained.Rebind(item);
            return retained;
        }
        switch (definition.HeldWeaponKind)
        {
            case HeldWeaponKind.Firearm:
                return new FirearmRuntime(item);
            default:
                throw new InvalidOperationException("未实现的手持行为：" + definition.HeldWeaponKind);
        }
    }

    // 在提交前一次性取得当前持枪身份与已经求值的枪口。
    internal bool TryCaptureShot(ItemId weapon, out WeaponShotOrigin origin)
    {
        origin = default;
        return isActiveAndEnabled && weapon.IsValid && mount &&
            CurrentWeapon?.ItemId == weapon && mount.TryCaptureShot(out origin) && origin.WeaponId == weapon;
    }

    // 先撤销手持身份，由角色结束已进入的行为，再释放旧动作可能引用的模型。
    private void ClearWeapon()
    {
        FirearmRuntime previous = CurrentWeapon;
        if (previous == null) return;
        CurrentWeapon = null;
        // 订阅者异常不能阻止其他订阅者撤销动作，也不能丢掉旧枪的冷却和解绑。
        if (WeaponChanged != null)
        {
            foreach (Action listener in WeaponChanged.GetInvocationList())
            {
                try { listener(); }
                catch (Exception error) { Debug.LogException(error, this); }
            }
        }
        if (previous.NeedsRetention(Time.timeAsDouble))
            coolingWeapons[previous.ItemId] = previous;
        ReleaseModel();
    }

    // 角色停用时释放显示资源，装备数据仍由数据端持有。
    private void OnDisable()
    {
        inventoryChanges.Dispose();
        SyncWeapon();
    }
}
