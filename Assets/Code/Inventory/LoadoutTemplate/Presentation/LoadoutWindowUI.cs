using SDC.Events;
using SDC.Presentation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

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
        [SerializeField] private UnityEngine.EventSystems.EventSystem pointerInput;
        [SerializeField] private GameObject battleTrim;
        [SerializeField] private Image backdrop;
        [SerializeField] private Color lobbyShade = new Color32(4, 9, 14, 184);
        private EventSubscription states;
        private object route;
        private bool isOpen, cursorCaptured;
        public bool IsOpen => isOpen;
        public bool ConsumesEscape
        {
            get
            {
                var drag = GetComponent<LoadoutDragController>();
                return drag && (drag.IsDragging || drag.IsWaiting || drag.CancelledThisFrame);
            }
        }
        internal bool IsLobby { get; private set; }
        internal bool IsExternal(Component view) => lootRoot && view && view.transform.IsChildOf(lootRoot.transform);
        private bool IsLootOpen => isOpen && lootRoot && lootRoot.activeSelf;

        // 先订阅角色状态再请求同步，窗口重新启用时可收到完整快照。
        private void OnEnable()
        {
            if (!bindings || !windowRoot || transform.IsChildOf(windowRoot.transform))
            { Debug.LogWarning("背包窗口缺少有效的面板绑定或独立显隐根。", this); return; }
            if (!bindings.ValidateConfiguration(out string error)) { Debug.LogWarning(error, this); return; }
            Display(false, false);
            var bus = EventBus.Global;
            route = bindings.Route; // 停用期间角色可能已销毁，关窗仍沿用本次绑定的地址。
            states = bus.Subscribe<LoadoutWindowState>(LoadoutChannels.WindowChanged, route, this, OnState);
            bus.Publish(LoadoutChannels.WindowStateRequested, route);
        }

        // 将本地按键转换为窗口意图。
        private void Update()
        {
            if (IsLobby || Keyboard.current?.tabKey.wasPressedThisFrame != true || LocalCursor.HasOtherPointer(cursorCaptured)) return;
            if (isOpen) Close();
            else OpenBackpack();
        }

        public void OpenBackpack() => RequestOpen(true);

        // 请求角色结束当前背包或拾取会话。
        public void Close() => RequestOpen(false);

        // 整备页由大厅统一处理返回、确认和光标。背包仍使用原有的一套装备、容器和拖拽绑定。
        public void ConfigureLobby()
        {
            IsLobby = true;
            battleTrim.SetActive(false);
            backdrop.sprite = null;
            backdrop.color = lobbyShade;
            bindings.UseLocalRoute(gameObject);
            var canvas = windowRoot.GetComponent<Canvas>();
            canvas.GetComponent<CanvasScaler>().enabled = false;
            var root = (RectTransform)canvas.transform;
            root.anchorMin = root.anchorMax = root.pivot = Vector2.one * 0.5f;
            root.anchoredPosition3D = Vector3.zero;
            root.sizeDelta = new Vector2(1920f, 1080f);
            root.localScale = Vector3.one;
            windowRoot.GetComponentInChildren<LoadoutLeftTabsUI>(true).EquipmentOnly();
            lootBindings.SetStorageTitle("本地仓库");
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
            if (hadLoot && (!update.HasLoot || !ReferenceEquals(bindings.Session, update.Session))) lootBindings?.Clear();
            if (isOpen != open || hadLoot != update.HasLoot) Display(open, update.HasLoot);
            bindings.Apply(update);
            if (update.Loot != null) lootBindings.Bind(update.Loot, update.Session);
        }

        // 窗口承担指针输入、面板显隐及光标恢复。
        private void Display(bool open, bool loot)
        {
            if (open && !isOpen && pointerInput && !UnityEngine.EventSystems.EventSystem.current)
            {
                var events = Instantiate(pointerInput);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(events.gameObject, gameObject.scene);
            }
            // Canvas 失活过程中不能重新挂接拖动物品，先在层级仍可用时还原。
            if (!open || IsLootOpen && !loot)
            {
                var drag = GetComponent<LoadoutDragController>();
                drag?.CancelDrag();
                drag?.HidePointer();
            }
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
            route = null;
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
