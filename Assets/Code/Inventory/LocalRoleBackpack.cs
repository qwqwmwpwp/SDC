using RPG4.Backpack.Core;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.EventSystems;

// 只为本地玩家绑定背包窗口、战利品交互和指针输入。
[DefaultExecutionOrder(-50), DisallowMultipleComponent]
public sealed class LocalRoleBackpack : MonoBehaviour
{
    [SerializeField] private CharacterEquipment equipment;
    [SerializeField] private LoadoutWindowUI window;
    [SerializeField] private EventSystem pointerInput;
    private EventSubscription windowChanges;
    public RoleLoadoutController Role => equipment.Role;
    public bool IsOpen => window && window.IsOpen;

    // 在窗口启用前绑定同一角色的装备连接键。
    private void Awake()
    {
        if (!equipment || !equipment.isActiveAndEnabled || !window || !pointerInput)
        {
            Debug.LogError("本地背包缺少角色装备、窗口或指针输入。", this);
            enabled = false;
            return;
        }
        window.BindLocalOwner(equipment.OwnerKey);
    }

    // 订阅此玩家自己的窗口开关。
    private void OnEnable()
    {
        var bindings = window.GetComponent<LoadoutTemplateUI>();
        windowChanges = EventBus.Global.Subscribe<bool>(LoadoutChannels.WindowChanged, bindings.WindowSource, this, OnWindowChanged);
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

    // 供本地交互入口打开原版战利品面板，距离、权限和会话由原控制器校验。
    public bool OpenLoot(LootSource source, Transform anchor, out string error)
    {
        EnsurePointerInput();
        return window.GetComponent<LootWindowUI>().Open(source, Role, transform, anchor, out error);
    }

    // 关闭本地窗口并释放其事件订阅。
    private void OnDisable()
    {
        windowChanges.Dispose();
        if (window && window.IsOpen) window.Close();
    }
}
