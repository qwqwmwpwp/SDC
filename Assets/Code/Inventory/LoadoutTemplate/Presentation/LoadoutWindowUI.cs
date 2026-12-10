using RPG4.Backpack.Core;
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
        private EventSubscription states;
        private bool isOpen, cursorCaptured, savedCursorVisible;
        private CursorLockMode savedCursorLock;
        public bool IsOpen => isOpen;
        public bool IsLootOpen => isOpen && lootRoot && lootRoot.activeSelf;

        // 先订阅角色状态再请求同步，窗口重新启用时可收到完整快照。
        private void OnEnable()
        {
            if (!bindings || !windowRoot || transform.IsChildOf(windowRoot.transform))
            { Debug.LogWarning("背包窗口缺少有效的面板绑定或独立显隐根。", this); return; }
            if (!bindings.ValidateConfiguration(out string error)) { Debug.LogWarning(error, this); return; }
            Display(false, false);
            states = EventBus.Global.Subscribe<LoadoutWindowState>(LoadoutChannels.WindowChanged, bindings.Route, this, OnState);
            EventBus.Global.Publish(LoadoutChannels.WindowStateRequested, bindings.Route);
        }

        // 初始打开请求在控制器和视图均已启用后发出。
        private void Start() { if (initiallyOpen) OpenBackpack(); }

        // 将本地按键转换为窗口意图。
        private void Update()
        {
            if (states.IsAlive && Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame)
                RequestOpen(!isOpen);
        }

        // 公开普通背包的打开入口。
        public void OpenBackpack() => RequestOpen(true);

        // 请求角色结束当前背包或拾取会话。
        public void Close() => RequestOpen(false);

        // 通过角色地址传递开关意图。
        private void RequestOpen(bool open)
        {
            if (states.IsAlive) EventBus.Global.Publish(LoadoutChannels.WindowRequested, bindings.Route, open);
        }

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
            if (!ReferenceEquals(bindings.Session, update.Session)) lootBindings?.Clear();
            Display(update.Session != null, update.HasLoot);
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
            if (open && showCursor && !cursorCaptured)
            {
                savedCursorVisible = Cursor.visible;
                savedCursorLock = Cursor.lockState;
                cursorCaptured = true;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            if (!open) RestoreCursor();
        }

        // 窗口停用时通知角色释放输入占用。
        private void OnDisable()
        {
            if (isOpen) Close();
            states.Dispose();
            bindings?.Disconnect();
            lootBindings?.Clear();
            if (windowRoot && !transform.IsChildOf(windowRoot.transform)) Display(false, false);
            else RestoreCursor();
        }

        // 窗口关闭时恢复开窗前的光标设置。
        private void RestoreCursor()
        {
            if (!cursorCaptured) return;
            Cursor.lockState = savedCursorLock;
            Cursor.visible = savedCursorVisible;
            cursorCaptured = false;
        }
    }
}
