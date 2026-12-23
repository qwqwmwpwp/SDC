using System;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 只为本机操作者创建背包窗口，并将拾取交互定位到其角色库存。
[DefaultExecutionOrder(5), DisallowMultipleComponent] // 在角色帧末扣弹提交后刷新可见库存。
public sealed class LocalRoleBackpack : MonoBehaviour
{
    [SerializeField] private RoleLoadoutController role;
    [SerializeField] private GameObject roleAddress;
    [SerializeField] private string ownerKey = "local-player"; // 独立背包示例使用与面板相同的本机地址。
    [SerializeField, Min(.1f)] private float interactionDistance = 3f;
    private ILoadoutConnection connection;
    private LocalLoadoutWindow window;
    public RoleLoadoutController Role => role;
    internal float InteractionDistance => Mathf.Clamp(interactionDistance, .1f, 20f);
    public bool IsOpen => window?.IsWindowOpen == true;
    public event Action WindowOpened;

    // 战场在激活角色前传入本人的库存连接，停用再启用仍沿用同一连接。
    internal void Bind(RoleLoadoutController owner, ILoadoutConnection inventory)
    {
        if (owner != role) throw new InvalidOperationException("背包和角色装备引用的库存不一致。");
        connection = inventory;
    }

    // 将本地窗口绑定到该操作者的库存和对应面板路由。
    private void OnEnable()
    {
        if (!role || (!roleAddress && string.IsNullOrWhiteSpace(ownerKey)))
        {
            Debug.LogError("本地背包缺少角色库存或面板路由。", this);
            return;
        }
        if (connection == null)
        {
            // 独立背包示例没有玩家和角色地址，只有此入口直接创建本地库存。
            if (roleAddress || GetComponentInParent<Player>()) return;
            if (!role.InitializeAuthority(0, out string error)) { Debug.LogError(error, this); return; }
        }
        object route = roleAddress ? (object)roleAddress : string.Intern(ownerKey);
        window = new LocalLoadoutWindow(role, route, connection);
        window.WindowOpened += OnWindowOpened;
        window.Connect();
    }

    // 让本机角色在开窗当帧撤回武器操作。
    private void OnWindowOpened() => WindowOpened?.Invoke();

    // 在角色帧结束时合并更新当前窗口的物品显示。
    private void LateUpdate() => window?.Refresh();

    // 向当前本机会话提交拾取来源与交互距离。
    public bool OpenLoot(LootSource source, Transform anchor, out string error)
    {
        if (window != null) return window.OpenLoot(source, transform, anchor, interactionDistance, out error);
        error = "本地背包不可用。";
        return false;
    }

    // 停用时终止本次交互并释放本地事件。
    private void OnDisable()
    {
        if (window == null) return;
        var closing = window;
        window = null;
        closing.WindowOpened -= OnWindowOpened;
        closing.Dispose();
    }
}
