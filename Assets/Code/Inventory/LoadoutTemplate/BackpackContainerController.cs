using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 指定容器初始化时放入的物品定义、格子坐标和数量。
    [Serializable]
    public sealed class ContainerInitialContent
    {
        public LoadoutItemDefinition definition;
        public Vector2Int origin;
        [Min(1)] public int count = 1;
    }

    /// <summary>稳定容器入口，容器本体槽与储物实例成组交换。</summary>
    [DisallowMultipleComponent]
    public sealed class BackpackContainerController : MonoBehaviour, IRoleDisplayEndpoint
    {
        [Header("容器初始参数")]
        [SerializeField] private string containerId = "backpack";
        [SerializeField] private bool autoGenerateInstanceId = true;
        [SerializeField] private ContainerKind containerType = ContainerKind.Backpack;
        [SerializeField] private Vector2Int gridSize = new Vector2Int(BackpackContainerData.MaxColumns, 3);
        [SerializeField] private ContainerLayoutMode layoutMode = ContainerLayoutMode.Rectangle;
        [SerializeField] private Vector2Int[] validCells = Array.Empty<Vector2Int>();
        [SerializeField] private Sprite containerIcon;
        [SerializeField] private LoadoutItemDefinition containerItemDefinition;
        [SerializeField] private LoadoutSlotRule containerSlotRule;
        [Header("容器初始物品（默认空）")]
        [SerializeField] private ContainerInitialContent[] contents = Array.Empty<ContainerInitialContent>();
        private LoadoutSlotEndpoint bodyEndpoint;
        private LoadoutSlotRule fallbackRule;
        private string emptyId = "/empty";
        internal string EmptyId => emptyId;
        internal LoadoutItemDefinition BodyDefinition => containerItemDefinition;
        internal IEnumerable<ContainerInitialContent> InitialContents => contents ?? Array.Empty<ContainerInitialContent>();
        // 储物和角色归属都来自本体槽，副本直接绑定已恢复的槽位。
        internal void Bind(LoadoutSlotEndpoint body, int? version = null)
        {
            bodyEndpoint = body;
            if (version.HasValue) revision = version.Value;
        }
        private int revision;
        private readonly object eventSource = new object();

        public BackpackContainerData Container => bodyEndpoint?.Item?.Storage;
        public bool IsReady => this != null && Container != null && isActiveAndEnabled && bodyEndpoint.IsAvailable;
        public object EventSource => eventSource;
        public ILoadoutEndpoint BodyEndpoint => bodyEndpoint;
        (string id, int revision, int contents, bool ready) IRoleDisplayEndpoint.DisplayVersion =>
            (Container?.Id ?? emptyId, revision, 0, IsReady);
        public ContainerSnapshot Snapshot => Container == null
            ? new ContainerSnapshot(emptyId, containerType, null, validCells: Array.Empty<Vector2Int>(),
                eventSource: EventSource, revision: revision, isReady: false)
            : new ContainerSnapshot(Container.Id, Container.Kind, Container.Icon, Container.Items, Container.ValidCells,
                EventSource, revision, rejectContainers: Container.RejectContainers, isReady: IsReady);
        public event Action<BackpackContainerController> Changed;

        // 启用时公布初始化完成的容器和本体槽。
        private void OnEnable()
        {
            if (bodyEndpoint == null) return;
            PublishChanged(); bodyEndpoint.PublishChanged();
        }
        private void OnDisable()
        {
            PublishChanged(); bodyEndpoint?.PublishChanged();
        }
        private void OnDestroy()
        {
            if (fallbackRule != null) Destroy(fallbackRule);
        }

        // 只准备候选槽。角色整批校验通过后再绑定，失败重试不会沿用上一次的装备。
        internal bool TryPrepareBody(RoleSlotConfiguration slot, LoadoutKit kit, out LoadoutSlotEndpoint endpoint, out string error)
        {
            error = null;
            endpoint = bodyEndpoint;
            if (endpoint != null) return true;

            if (string.IsNullOrWhiteSpace(containerId)) return Fail("容器编号或编号前缀不能为空。", out error);
            if (containerItemDefinition != null && containerItemDefinition.ContainerType != containerType)
                return Fail("容器定义与初始容器类别不匹配。", out error);
            string runtimeId = autoGenerateInstanceId ? containerId + "@" + Guid.NewGuid().ToString("N") : containerId;
            ItemDisplayData bodyItem;
            if (kit != null) bodyItem = kit.Items[slot.slotId];
            else if (!CreateInitialBody(runtimeId, out bodyItem, out error)) return false;
            LoadoutSlotRule rule = containerSlotRule;
            if (rule == null)
            {
                if (fallbackRule == null) fallbackRule = LoadoutSlotRule.CreateRuntime(ContainerTag);
                rule = fallbackRule;
            }
            // 角色侧统一校验完整物品，容器有独立标签规则时才补查一次。
            if (rule != slot.rule && !rule.Accepts(bodyItem, out error)) return false;
            endpoint = CreateBody(runtimeId + "/slot", rule, bodyItem, runtimeId + "/empty");
            return true;
        }

        // 恢复库存时只重建绑定到当前实例的回调，保留储物与空槽标识。
        internal LoadoutSlotEndpoint CreateBody(string id, LoadoutSlotRule rule, ItemDisplayData item, string empty)
        {
            emptyId = empty;
            return new LoadoutSlotEndpoint(id, rule, item,
                () => this != null && isActiveAndEnabled, () => revision++, PublishChanged);
        }

        private BackpackTag ContainerTag => new BackpackTag("GameItems.Equipment.Containers." + containerType);

        private bool CreateInitialBody(string runtimeId, out ItemDisplayData bodyItem, out string error)
        {
            bodyItem = null;
            if (!TryBuildShape(out var shape, out error)) return false;
            var initialItems = new List<ItemDisplayData>();
            foreach (ContainerInitialContent content in InitialContents)
            {
                if (content == null || content.definition == null || content.count < 1)
                    return Fail("容器初始物品需要物品定义和正整数数量。", out error);
                initialItems.Add(content.definition.Create(runtimeId + "/content/" + initialItems.Count,
                    content.origin, content.count));
            }
            if (!BackpackContainerData.TryCreate(runtimeId, containerType, containerItemDefinition != null
                ? containerItemDefinition.Icon : containerIcon, shape, initialItems, out BackpackContainerData created, out error)) return false;
            var tag = ContainerTag;
            bodyItem = containerItemDefinition != null
                ? containerItemDefinition.Create(runtimeId + "/body", Vector2Int.zero, storage: created)
                : new ItemDisplayData(runtimeId + "/body", Vector2Int.zero, Vector2Int.one, containerIcon,
                    name: containerType.ToString(), containerType: containerType, itemType: tag, equipmentType: tag, storage: created);
            return true;
        }

        internal bool TryBuildShape(out IReadOnlyList<Vector2Int> shape, out string error)
        {
            // 显式格子的边界和重复检查由 BackpackContainerData.TryCreate 统一完成。
            shape = validCells ?? Array.Empty<Vector2Int>();
            error = null;
            if (layoutMode == ContainerLayoutMode.Coordinates) return true;
            if (layoutMode != ContainerLayoutMode.Rectangle) return Fail("数据容器使用矩形或显式有效格配置。", out error);
            if (gridSize.x < 1 || gridSize.x > BackpackContainerData.MaxColumns || gridSize.y < 1
                || (long)gridSize.x * gridSize.y > int.MaxValue)
                return Fail("容器列数必须在 1 到 5 之间，行数须为正数且总格数不能超出索引范围。", out error);
            var cells = new List<Vector2Int>(gridSize.x * gridSize.y);
            for (int y = 0; y < gridSize.y; y++)
            for (int x = 0; x < gridSize.x; x++) cells.Add(new Vector2Int(x, y));
            shape = cells;
            return true;
        }
        public bool TryPrepare(IReadOnlyList<ItemDisplayData> items, out object prepared, out string error)
        {
            prepared = null;
            if (!IsReady) return Fail("容器当前不可用。", out error);
            if (!Container.TryPrepare(items, out BackpackContainerData.PreparedContents contents, out error)) return false;
            prepared = contents; return true;
        }
        public void Commit(object prepared) { Container.Commit((BackpackContainerData.PreparedContents)prepared); revision++; }
        // 提交后通知容器观察者和所属角色。
        public void PublishChanged()
        {
            Changed?.Invoke(this);
            bodyEndpoint?.RoleOwner?.PublishRuntimeChanged();
        }
        private static bool Fail(string message, out string error) { error = message; return false; }
    }
}
