using SDC.Events;
using SDC.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RPG4.LoadoutTemplate
{
    /// <summary>发送窗口意图并显示角色推送的状态，管理本地光标。</summary>
    [DefaultExecutionOrder(-12), DisallowMultipleComponent]
    public sealed class LoadoutWindowUI : MonoBehaviour
    {
        [SerializeField] private LoadoutTemplateUI bindings;
        [SerializeField] private GameObject windowRoot;
        [Tooltip("地面、战利品和仓库共用的右栏根节点。")]
        [SerializeField] private GameObject lootRoot;
        [SerializeField] private LootContainerListUI lootBindings;
        [Tooltip("仅独立背包示例使用。战场和整备在启用前绑定各自的对象。")]
        [SerializeField] private string ownerKey = "local-player";
        private EventSubscription states, receipt;
        private LoadoutDragController drag;
        private LootPage page;
        private object route;
        private bool isOpen, cursorCaptured;
        public bool IsOpen => isOpen;
        internal LoadoutWindowSession Session => bindings?.Session;
        public bool IsBusy => Session?.IsWaiting == true || drag && drag.IsDragging;
        public bool ConsumesEscape => IsBusy || drag && drag.CancelledThisFrame;
        internal bool IsLobby { get; private set; }
        internal void InspectWeapon(string id)
        {
            if (IsLobby && isOpen && !ConsumesEscape)
            {
                drag.HidePointer();
                EventBus.Global.Publish(LoadoutChannels.InspectWeapon, route, id);
            }
        }
        internal bool IsExternal(Component view) => lootRoot && view && view.transform.IsChildOf(lootRoot.transform);
        private bool IsLootOpen => isOpen && lootRoot && lootRoot.activeSelf;

        // 先订阅角色状态再请求同步，窗口重新启用时可收到完整快照。
        private void OnEnable()
        {
            drag = GetComponent<LoadoutDragController>();
            if (!bindings || !drag || !windowRoot || transform.IsChildOf(windowRoot.transform))
            { Debug.LogWarning("背包窗口缺少有效的面板绑定或独立显隐根。", this); return; }
            if (!bindings.ValidateConfiguration(out string error)) { Debug.LogWarning(error, this); return; }
            // 整备和战场在停用后保留对象绑定，独立示例重新读取配对标识。
            if (route is not GameObject)
            {
                if (string.IsNullOrWhiteSpace(ownerKey)) { Debug.LogError("独立背包缺少窗口标识。", this); return; }
                route = string.Intern(ownerKey);
            }
            Display(false, false);
            var bus = EventBus.Global;
            states = bus.Subscribe<LoadoutWindowState>(LoadoutChannels.WindowChanged, route, this, OnState);
            bus.Publish(LoadoutChannels.WindowStateRequested, route);
        }

        // 将本地按键转换为窗口意图。
        private void Update()
        {
            var keys = Keyboard.current;
            if (IsLobby || keys == null || LocalCursor.HasOtherPointer(cursorCaptured)) return;
            if (keys.tabKey.wasPressedThisFrame)
            {
                if (isOpen) Close();
                else OpenBackpack();
            }
            else if (keys.qKey.wasPressedThisFrame) CycleLoot(false);
            else if (keys.eKey.wasPressedThisFrame) CycleLoot(true);
        }

        // 交接仍在进行时不换页，等待原请求回执。翻页本身要等主机复核距离后才替换显示。
        internal void CycleLoot(bool forward)
        {
            if (!IsLootOpen || page.Count < 2 || ConsumesEscape || LocalCursor.HasOtherPointer(cursorCaptured)) return;
            EventBus.Global.Publish(LoadoutChannels.CycleLoot, bindings.Session, (page.Id, forward));
        }

        public void OpenBackpack() => RequestOpen(true);

        // 请求角色结束当前背包或拾取会话。
        public void Close() => RequestOpen(false);

        // 战场窗口与角色分开挂载，首次启用前由本地玩家绑定地址。
        public void ConfigureBattle(GameObject owner) => route = owner;

        // 整备页的视觉差异由嵌套预制体覆盖，窗口只配置本地路由和仓库语义。
        public void ConfigureLobby(string storageTitle)
        {
            IsLobby = true;
            route = gameObject;
            lootBindings.SetStorageTitle(storageTitle);
        }

        // 通过角色地址传递开关意图。
        private void RequestOpen(bool open)
        {
            if (states.IsAlive) EventBus.Global.Publish(LoadoutChannels.WindowRequested, route, open);
        }

        // 只接受角色发布的状态，先激活根节点再填充对应面板。
        private void OnState(LoadoutWindowState update)
        {
            if (update.Session != null && !update.Session.IsActive) return;
            string error = "背包窗口缺少右栏容器列表。";
            if (update.HasLoot && update.Loot != null &&
                (!lootBindings || !lootBindings.ValidateConfiguration(out error)))
            {
                Debug.LogWarning(error, this);
                Close();
                return;
            }
            bool open = update.Session != null;
            bool hadLoot = IsLootOpen;
            bool sessionChanged = !ReferenceEquals(Session, update.Session);
            if (hadLoot && (!update.HasLoot || sessionChanged)) lootBindings?.Clear();
            // 每次开窗只绑定一次结果显示，取空、翻页和图标重建都不影响回执。
            if (sessionChanged)
            {
                receipt.Dispose();
                if (open) receipt = EventBus.Global.Subscribe<LoadoutOperationResult>(
                    LoadoutChannels.OperationCompleted, update.Session, this, drag.ShowResult);
            }
            if (isOpen != open || hadLoot != update.HasLoot) Display(open, update.HasLoot);
            bindings.Apply(update);
            if (update.Loot != null) lootBindings.Bind(update.Loot, update.Session, update.Page);
            page = update.Page;
            drag.RefreshHover();
        }

        // 窗口承担指针输入、面板显隐及光标恢复。
        private void Display(bool open, bool loot)
        {
            // 关窗结束会话。仅撤下右栏时，保留原请求的提示和随身栏悬停。
            if (!open)
            {
                drag.CancelDrag();
                drag.HidePointer();
            }
            else if (IsLootOpen && !loot && drag.IsDragging) drag.CancelDrag();
            isOpen = open;
            if (lootRoot) lootRoot.SetActive(open && loot);
            windowRoot.SetActive(open);
            SetCursorCapture(open && !IsLobby);
        }

        // 窗口停用时通知角色释放输入占用。
        private void OnDisable()
        {
            if (isOpen) Close();
            states.Dispose();
            receipt.Dispose();
            if (!isOpen) return; // 正常关闭会同步收到空会话，只有路由已撤销时需要本地清理。
            bindings?.Disconnect();
            lootBindings?.Clear();
            if (windowRoot && !transform.IsChildOf(windowRoot.transform)) Display(false, false);
            else SetCursorCapture(false);
        }

        // 只在取得或释放指针时更新本地光标的占用计数。
        private void SetCursorCapture(bool capture)
        {
            if (cursorCaptured == capture) return;
            cursorCaptured = capture;
            LocalCursor.SetPointerActive(capture);
        }
    }
}
