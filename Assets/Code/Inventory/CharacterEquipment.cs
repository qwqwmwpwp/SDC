using System;
using System.Collections.Generic;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using RPG4.Combat;
using RPG4.LoadoutTemplate;
using SDC.Events;
using UnityEngine;
using UnityEngine.SceneManagement;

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
    private double nextFlash;
    private Player player;
    private EventSubscription inventoryChanges;
    internal CharacterFirearmInventory FirearmInventory { get; private set; }
    private readonly WeaponEmitter emitter = new WeaponEmitter();
    private readonly Dictionary<ItemId, FirearmActionState> coolingWeapons = new Dictionary<ItemId, FirearmActionState>();
    private readonly List<ItemId> expired = new List<ItemId>();
    public RoleLoadoutController Role => role;
    // 角色当前武器槽只暴露实际手持的动作实例。空手时为 null，同一物品重绑定时保留实例。
    public WeaponActionState CurrentWeapon { get; private set; }
    public event Action WeaponChanged;

    // 读取当前手持枪在本角色库存中的有弹兼容备用匣数。
    internal int CountSpareMagazines() => CurrentWeapon is FirearmActionState firearm
        ? FirearmInventory.CountSpareMagazines(firearm.Item) : 0;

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
        player = GetComponent<Player>();
        FirearmInventory = new CharacterFirearmInventory(role, player);
    }

    // 从初始化后的装备数据建立首帧手持模型。
    private void Start()
    {
        started = true;
        // 网络角色可能先激活，再收到首次手持快照。
        if (CurrentWeapon == null && role.EnsureInitialized(out _)) SyncWeapon();
    }

    // 订阅装备事务并恢复已有手持模型。
    private void OnEnable()
    {
        inventoryChanges = EventBus.Global.Subscribe<LoadoutCommitRecord>(LoadoutChannels.Committed, role, this, OnCommit);
        if (started && role.EnsureInitialized(out _)) SyncWeapon();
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
        var grips = ResolveGrips(role, entry);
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

    // 战场和背包展示按同一优先级选模型，预览不接管手持实例。
    internal static WeaponGrips ResolveGrips(RoleLoadoutController role, ItemDisplayData entry)
    {
        var item = entry?.RuntimeItem;
        if (item == null) return null;
        GameObject prefab = entry.HeldPrefab;
        if (!prefab && role.ManifestCatalog && role.ManifestCatalog.TryGet(item.ItemType, out ItemManifest manifest))
            prefab = manifest.HeldPrefab;
        if (!prefab) prefab = item.GetFragment<EquipmentFragment>()?.EquipPrefab;
        return prefab ? prefab.GetComponent<WeaponGrips>() : null;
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
                return new FirearmActionState(item, FirearmInventory);
            default:
                throw new InvalidOperationException("未实现的手持行为：" + definition.HeldWeaponKind);
        }
    }

    internal bool TryCaptureShot(ItemId weapon, out WeaponShotOrigin origin)
    {
        origin = default;
        return isActiveAndEnabled && weapon.IsValid && shown == weapon &&
            CurrentWeapon?.ItemId == weapon && mount.TryCaptureShot(out origin) && origin.WeaponId == weapon;
    }

    // 仅本机操作者和主机 AI 走帧末入口。持枪身份、阵营及枪口需在库存回调前固定。
    internal bool TryFire(int frame, Ray sight, CharacterHealth shooter, out WeaponShot shot)
    {
        shot = default;
        if (!player || !shooter || !shooter.isActiveAndEnabled || shooter.IsDead ||
            !TryCaptureShot(shown, out WeaponShotOrigin origin)) return false;
        Transform source = shooter.transform;
        int faction = shooter.Faction;
        var scene = source.gameObject.scene.GetPhysicsScene();
        if (!CurrentWeapon.TryCommitShot(frame, out shot)) return false;

        CombatContact[] claims = role.IsAuthority ? null : new CombatContact[shot.PelletCount];
        BulletImpacts impacts = emitter.Trace(scene, origin, sight, source, faction, shot, claims, out Vector3 forward);
        if (claims != null)
            CombatNetwork.SendShot(player, FirearmInventory.RequestId, shot, origin, sight, forward, claims);
        PlayShot(origin, false);
        if (claims == null)
        {
            CombatNetwork.BroadcastShot(player, shot);
            impacts.ApplyDamage();
        }
        return true;
    }

    // 可靠消息重传后多发可能同帧到达。只错开远端枪焰和后坐，不推迟伤害与扣弹。
    internal void PlayRemoteShot(WeaponShotOrigin origin)
    {
        double now = Time.timeAsDouble;
        double start = Math.Max(now, nextFlash);
        nextFlash = Math.Min(start + 0.05, now + 0.15);
        if (start > now) StartCoroutine(DelayedFlash(origin.WeaponId, (float)(start - now)));
        else PlayShot(origin, true);
    }

    private System.Collections.IEnumerator DelayedFlash(ItemId weapon, float seconds)
    {
        yield return new WaitForSeconds(seconds);
        if (TryCaptureShot(weapon, out var origin)) PlayShot(origin, true);
    }

    // 本机后坐由 CharacterWeaponExecution 连同镜头反馈提交，远端只需驱动挂点。
    private void PlayShot(WeaponShotOrigin origin, bool kick)
    {
        try { origin.Effects.Play(origin.Muzzle); }
        catch (Exception error) { Debug.LogException(error, this); }
        if (kick && mount && shown == origin.WeaponId) mount.Kick();
    }

    // 先撤销手持身份，由角色结束已进入的行为，再释放旧动作可能引用的模型。
    private void ClearWeapon()
    {
        if (nextFlash > Time.timeAsDouble) StopAllCoroutines();
        nextFlash = 0;
        WeaponActionState previous = CurrentWeapon;
        bool wasEquipped = shown.IsValid;
        CurrentWeapon = null;
        shown = ItemId.None;
        if (wasEquipped) WeaponChanged?.Invoke();
        // 主机的远端副本没有本地 AttackBehavior，换枪时也须中断尚未结束的换弹。
        if (previous is FirearmActionState { Reloading: true }) previous.Cancel();
        if (previous is FirearmActionState firearm && firearm.NeedsRetention(Time.timeAsDouble))
            coolingWeapons[firearm.ItemId] = firearm;
        if (sourceView) sourceView.Unbind();
        sourceView = null;
        if (mount && mount.Equipped) mount.Unequip();
    }

    // 角色停用时释放显示资源，装备数据仍由数据端持有。
    private void OnDisable()
    {
        inventoryChanges.Dispose();
        SyncWeapon();
    }
}
