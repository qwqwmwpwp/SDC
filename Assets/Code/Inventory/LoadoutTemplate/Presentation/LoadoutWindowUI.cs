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
        [Tooltip("接线战利品 UI 根节点。打开战利品来源时显示，普通打开背包时隐藏。")]
        [SerializeField] private GameObject lootRoot;
        [SerializeField] private LootWindowUI lootBindings;
        [SerializeField] private UnityEngine.EventSystems.EventSystem pointerInput;
        [SerializeField] private bool initiallyOpen;
        [SerializeField] private bool showCursor = true;
        private LoadoutWindowRoute route;
        private bool isOpen, cursorCaptured;
        public bool IsOpen => isOpen;
        public bool IsLootOpen => isOpen && lootRoot && lootRoot.activeSelf;

        // 先订阅角色状态再请求同步，窗口重新启用时可收到完整快照。
        private void OnEnable()
        {
            if (!bindings || !windowRoot || transform.IsChildOf(windowRoot.transform))
            { Debug.LogWarning("背包窗口缺少有效的面板绑定或独立显隐根。", this); return; }
            if (!bindings.ValidateConfiguration(out string error)) { Debug.LogWarning(error, this); return; }
            Display(false, false);
            route = LoadoutWindowRoute.For(bindings.Route);
            route.Changed += OnState;
            route.RequestState();
        }

        // 初始打开请求在控制器和视图均已启用后发出。
        private void Start() { if (initiallyOpen) OpenBackpack(); }

        // 将本地按键转换为窗口意图。
        private void Update()
        {
            if (Keyboard.current?.tabKey.wasPressedThisFrame == true && !LocalCursor.HasOtherPointer(cursorCaptured))
                RequestOpen(!isOpen);
        }

        // 公开普通背包的打开入口。
        public void OpenBackpack() => RequestOpen(true);

        // 请求角色结束当前背包或拾取会话。
        public void Close() => RequestOpen(false);

        // 整备页由大厅统一处理返回、确认和光标。背包仍使用原有的一套装备、容器和拖拽绑定。
        public void ConfigureLobby()
        {
            initiallyOpen = false;
            showCursor = false;
            bindings.UseLocalRoute(gameObject);
            var canvas = windowRoot.GetComponent<Canvas>();
            canvas.GetComponent<UnityEngine.UI.CanvasScaler>().enabled = false;
            var root = (RectTransform)canvas.transform;
            root.anchorMin = root.anchorMax = root.pivot = Vector2.one * 0.5f;
            root.anchoredPosition3D = Vector3.zero;
            root.sizeDelta = new Vector2(1920f, 1080f);
            root.localScale = Vector3.one;
            windowRoot.GetComponentInChildren<LoadoutLeftTabsUI>(true).EquipmentOnly();
            lootRoot.GetComponentInChildren<ContainerUI>(true).StorageTitle = "本地仓库";
        }

        // 通过角色地址传递开关意图。
        private void RequestOpen(bool open) => route?.RequestOpen(open);

        // 只接受角色发布的状态，先激活根节点再填充对应面板。
        private void OnState(LoadoutWindowState update)
        {
            if (update.Session != null && !update.Session.IsActive) return;
            if (update.HasLoot && update.Loot != null &&
                (lootBindings == null || !lootBindings.ValidateSections(update.Loot, out _)))
            {
                Debug.LogWarning("战利品分区与窗口配置不匹配。", this);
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
            isOpen = open;
            if (lootRoot) lootRoot.SetActive(open && loot);
            windowRoot.SetActive(open);
            SetCursorCapture(open && showCursor);
        }

        // 窗口停用时通知角色释放输入占用。
        private void OnDisable()
        {
            if (isOpen) Close();
            if (route != null) route.Changed -= OnState;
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
