using RPG4.Backpack.Items;
using RPG4.Combat;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 将每个角色独立的装备状态同步到共用手持挂点。
[DefaultExecutionOrder(-51), DisallowMultipleComponent]
public sealed class CharacterEquipment : MonoBehaviour
{
    [SerializeField] private RoleLoadoutController role;
    [SerializeField] private CharacterWeaponMount mount;
    [SerializeField] private LoadoutItemDefinition startingRifle;
    [SerializeField] private WeaponGrips rifleGrips;
    private ItemId shown;
    private WeaponView sourceView;
    private bool started;
    public RoleLoadoutController Role => role;
    internal string OwnerKey => "sdc-player/" + GetInstanceID();

    // 向本角色装备数据端提交选槽请求，沿用装备事务的校验与失败原因。
    internal bool TrySelectWeapon(LoadoutSlotId slot, out string error)
    {
        if (isActiveAndEnabled && role && role.isActiveAndEnabled)
            return role.TrySelectWeapon(slot, out error);
        error = "角色装备未启用。";
        return false;
    }

    // 在装备数据端启用前绑定本角色独立的连接键。
    private void Awake()
    {
        if (!role || !mount || !startingRifle || !mount.CanEquip(rifleGrips))
        {
            Debug.LogError("角色装备缺少数据端或有效的初始武器挂点。", this);
            enabled = false;
            return;
        }
        role.BindLocalOwner(OwnerKey);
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
        if (role.AffectsEquippedWeapon(commit)) SyncWeapon();
    }

    // 读取角色当前装备，同一物品只刷新附属模型。
    private void SyncWeapon()
    {
        ItemDisplayData entry = role.CurrentWeaponEntry();
        RuntimeItem item = entry?.RuntimeItem;
        if (item == null) { ClearWeapon(); return; }
        if (shown == item.ItemId && mount.Equipped)
        {
            if (sourceView) sourceView.ApplyItemState(item);
            return;
        }
        ClearWeapon();
        if (entry.DefinitionId == startingRifle.DefinitionId)
        {
            if (mount.TryEquip(rifleGrips)) shown = item.ItemId;
        }
        else if (SourceWeaponMount.TryEquip(mount, rifleGrips, item, out sourceView)) shown = item.ItemId;
        if (shown != item.ItemId) Debug.LogError("手持物品缺少可用的模型或握点：" + entry.DefinitionId, this);
    }

    // 解除武器模型监听并释放手持挂点。
    private void ClearWeapon()
    {
        if (sourceView) sourceView.Unbind();
        sourceView = null;
        if (mount && mount.Equipped) mount.Unequip();
        shown = ItemId.None;
    }

    // 角色停用时释放显示资源，装备数据仍由数据端持有。
    private void OnDisable()
    {
        if (role) role.Committed -= OnCommit;
        ClearWeapon();
    }
}
