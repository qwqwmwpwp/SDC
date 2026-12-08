using RPG4.Backpack.Items;
using RPG4.Backpack.Core;
using RPG4.Combat;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.EventSystems;

// 把原版角色、窗口与 SDC 的输入及手持挂点连接到同一份本地装备状态。
[DefaultExecutionOrder(-50), DisallowMultipleComponent]
public sealed class LocalRoleBackpack : MonoBehaviour
{
    [SerializeField] private RoleLoadoutController role;
    [SerializeField] private LoadoutWindowUI window;
    [SerializeField] private CharacterWeaponMount mount;
    [SerializeField] private LoadoutItemDefinition startingRifle;
    [SerializeField] private WeaponGrips rifleGrips;
    [SerializeField] private EventSystem pointerInput;
    private EventSubscription windowChanges;
    private ItemId shown;
    private WeaponView sourceView;
    private bool started;
    public RoleLoadoutController Role => role;
    public bool IsOpen => window && window.IsOpen;

    // 在原版组件启用前分配每个角色独立的连接键。
    private void Awake()
    {
        if (!role || !window || !pointerInput || !mount || !startingRifle || !mount.CanEquip(rifleGrips))
        {
            Debug.LogError("角色背包缺少角色、窗口或有效的初始武器挂点。", this);
            enabled = false;
            return;
        }
        string key = "sdc-player/" + GetInstanceID();
        role.BindLocalOwner(key);
        window.BindLocalOwner(key);
    }

    // 在首帧行为执行前绑定实际已初始化的装备。
    private void Start()
    {
        started = true;
        if (!role.EnsureInitialized(out string error)) { Debug.LogError(error, this); return; }
        SyncWeapon();
    }

    // 原版提交完成后才投影手持状态；重新启用时主动同步已有物品。
    private void OnEnable()
    {
        role.Committed += OnCommit;
        var bindings = window.GetComponent<LoadoutTemplateUI>();
        windowChanges = EventBus.Global.Subscribe<bool>(LoadoutChannels.WindowChanged, bindings.WindowSource, this, OnWindowChanged);
        if (started) SyncWeapon();
    }

    // 使用场景已有事件系统，缺省时为原版 uGUI 提供 Input System 指针事件。
    private void EnsurePointerInput()
    {
        if (EventSystem.current) return;
        EventSystem events = Instantiate(pointerInput);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(events.gameObject, gameObject.scene);
    }

    // 开窗前准备指针输入，使普通背包与外部战利品窗口共用原版拖动管线。
    private void OnWindowChanged(bool open)
    {
        if (open) EnsurePointerInput();
    }

    // 仅处理可能改变实际手持身份或装备结构的事务。
    private void OnCommit(LoadoutCommitRecord commit)
    {
        if (role.AffectsEquippedWeapon(commit)) SyncWeapon();
    }

    // 读取原版武器回退结果，同一实例的快照变化只刷新附属模型。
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

    // 供本地交互入口打开原版战利品面板，距离、权限和会话由原控制器校验。
    public bool OpenLoot(LootSource source, Transform anchor, out string error)
    {
        EnsurePointerInput();
        return window.GetComponent<LootWindowUI>().Open(source, role, transform, anchor, out error);
    }

    // 解除运行物品监听并释放当前双手模型。
    private void ClearWeapon()
    {
        if (sourceView) sourceView.Unbind();
        sourceView = null;
        if (mount && mount.Equipped) mount.Unequip();
        shown = ItemId.None;
    }

    // 关闭角色时归还鼠标并释放当前表现，装备数据继续由角色组件持有。
    private void OnDisable()
    {
        if (role) role.Committed -= OnCommit;
        windowChanges.Dispose();
        if (window && window.IsOpen) window.Close();
        ClearWeapon();
    }
}
