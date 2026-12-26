using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    [Serializable]
    public sealed class RoleSlotConfiguration
    {
        public LoadoutSlotId slotId;
        public BackpackContainerController containerController;
        public LoadoutSlotRule rule;
        public LoadoutItemDefinition initialItem;
        public string initialItemId;
    }

    /// <summary>十个槽位共用的数据端点。</summary>
    public sealed class LoadoutSlotEndpoint : IRoleDisplayEndpoint
    {
        private readonly string id;
        private readonly Func<bool> available;
        private readonly Action committed;
        private readonly Action changed;
        private readonly object eventSource = new object();
        private ItemDisplayData item;
        private int revision;
        private RoleLoadoutController roleOwner;
        private LoadoutSlotRule independentRule;
        internal LoadoutSlotEndpoint(string id, LoadoutSlotRule rule, ItemDisplayData item,
            Func<bool> available, Action committed = null, Action changed = null)
        {
            this.id = id; Rule = rule; this.item = item?.At(Vector2Int.zero);
            this.available = available; this.committed = committed; this.changed = changed;
        }
        public object EventSource => eventSource;
        (string id, int revision, int contents, bool ready) IRoleDisplayEndpoint.DisplayVersion =>
            (id, revision, item?.Storage?.Revision ?? 0, IsAvailable);
        internal string Id => id;
        internal int Revision => revision;

        // 单发事务原位更新物品后推进当前手持槽版本。
        internal void AdvanceShotRevision() => revision++;
        // 只更新副本值，保留界面订阅使用的稳定端点身份。
        internal void Restore(ItemDisplayData value, int version)
        {
            item = value;
            revision = version;
        }
        public LoadoutSlotRule Rule { get; private set; }
        public ItemDisplayData Item => item;
        internal RoleLoadoutController RoleOwner => roleOwner;
        internal bool IsAvailable => available() && (roleOwner == null || roleOwner.isActiveAndEnabled);
        public ContainerSnapshot Snapshot => Capture(Rule);
        internal ContainerSnapshot Capture(LoadoutSlotRule rule) => new ContainerSnapshot(id, item?.ContainerType ?? ContainerKind.None,
            item?.Icon, item == null ? Array.Empty<ItemDisplayData>() : new[] { item }, eventSource: EventSource,
            revision: revision, isSlot: true, rule: rule, rejectContainers: false, isReady: IsAvailable);
        internal bool CanAttachRole(RoleLoadoutController owner) => roleOwner == null || roleOwner == owner;
        internal void AttachRole(RoleLoadoutController owner, LoadoutSlotRule rule)
        {
            if (roleOwner == null) independentRule = Rule;
            roleOwner = owner; Rule = rule; revision++;
        }
        internal void DetachRole(RoleLoadoutController owner)
        {
            if (!ReferenceEquals(roleOwner, owner)) return;
            roleOwner = null; Rule = independentRule; independentRule = null; revision++;
            PublishChanged();
        }
        public bool TryPrepare(IReadOnlyList<ItemDisplayData> items, out object prepared, out string error)
        {
            prepared = null;
            if (!LoadoutOperations.Validate(Snapshot, items, out error)) return false;
            prepared = items.Count == 0 ? null : items[0].At(Vector2Int.zero); return true;
        }
        public void Commit(object prepared) { item = (ItemDisplayData)prepared; revision++; committed?.Invoke(); }
        // 槽位提交后统一通知储物容器与角色。
        public void PublishChanged() { changed?.Invoke(); roleOwner?.PublishRuntimeChanged(); }
    }

    /// <summary>持有十个槽位及四个稳定容器入口的角色控制器。</summary>
    [DisallowMultipleComponent]
    public sealed partial class RoleLoadoutController : MonoBehaviour
    {
        internal event Action Unavailable;
        public event Action RulesChanged;

        // 预占不改变格子版本。只把编号交给正在查看私人库存的本人，不向观察者公开物品。
        public ulong[] CaptureReservations()
        {
            if (consumableReservations.Count == 0) return null;
            var values = new ulong[consumableReservations.Count];
            int i = 0;
            foreach (var id in consumableReservations.Keys) values[i++] = id.Value;
            return values;
        }
        [SerializeField] private RoleSlotConfiguration[] slots = Array.Empty<RoleSlotConfiguration>();
        private readonly Dictionary<LoadoutSlotId, LoadoutSlotEndpoint> endpoints = new Dictionary<LoadoutSlotId, LoadoutSlotEndpoint>();
        private bool initialized;
        internal IReadOnlyList<RoleSlotConfiguration> Configuration => slots;

        // 库存停用时通知正在使用它的本地交互结束。
        private void OnDisable() => Unavailable?.Invoke();

        // 释放装备占用的容器和物品预留。
        private void OnDestroy()
        {
            ClearRuntimeReservations();
            foreach (LoadoutSlotEndpoint endpoint in endpoints.Values) endpoint.DetachRole(this);
        }
        public bool EnsureInitialized(out string error)
        {
            error = initialized ? null : "角色库存尚未就绪。";
            return initialized;
        }

        public bool CanSuspend => initialized && IsAuthority && consumableReservations.Count == 0 &&
            !CommitCoordinator.IsExecuting && !CommitCoordinator.IsPublishing;

        // 只在本局内交接已提交的十槽数据，不保存控制器、端点回调或网络副本。
        public sealed class SuspendedLoadout
        {
            private readonly uint actorId;
            private readonly LoadoutStateVersion version;
            private readonly LoadoutSlotId selection;
            private (LoadoutSlotId Slot, string Id, ItemDisplayData Item, int Revision,
                string EmptyId, int GridRevision)[] saved;

            internal SuspendedLoadout(RoleLoadoutController role)
            {
                actorId = role.ActorId;
                version = role.CaptureStateVersion();
                selection = role.selectedWeaponSlot;
                saved = new (LoadoutSlotId, string, ItemDisplayData, int, string, int)[role.slots.Length];
                for (int i = 0; i < saved.Length; ++i)
                {
                    var slot = role.slots[i];
                    var body = role.endpoints[slot.slotId];
                    var grid = slot.containerController;
                    saved[i] = (slot.slotId, body.Id, body.Item, body.Revision, grid?.EmptyId,
                        ((IRoleDisplayEndpoint)grid)?.DisplayVersion.revision ?? 0);
                }
            }

            // 唤醒沿用原物品树、选槽和事务版本，重新绑定新实例的容器入口。
            public void Resume(RoleLoadoutController role, uint id)
            {
                if (saved == null || id != actorId || role.initialized || role.replicaAudience.HasValue)
                    throw new InvalidOperationException("休眠库存与角色身份不符。");
                foreach (var entry in saved)
                {
                    var slot = role.RequireSlot(entry.Slot);
                    var grid = slot.containerController;
                    var endpoint = entry.Slot.HasStorage()
                        ? grid.CreateBody(entry.Id, slot.rule, entry.Item, entry.EmptyId)
                        : new LoadoutSlotEndpoint(entry.Id, slot.rule, entry.Item, () => role && role.isActiveAndEnabled);
                    endpoint.AttachRole(role, slot.rule);
                    endpoint.Restore(entry.Item, entry.Revision);
                    if (entry.Slot.HasStorage()) grid.Bind(endpoint, entry.GridRevision);
                    role.endpoints.Add(entry.Slot, endpoint);
                }
                role.ActorId = actorId;
                role.selectedWeaponSlot = selection;
                role.commitCoordinator = new LoadoutCommitCoordinator(role, version);
                role.IsAuthority = role.initialized = true;
                saved = null; // 已转交的物品不能再次绑定到另一个实例。
            }
        }

        public SuspendedLoadout Suspend()
        {
            if (!CanSuspend) throw new InvalidOperationException("库存仍有待完成的操作。");
            var saved = new SuspendedLoadout(this);
            initialized = IsAuthority = false;
            return saved;
        }

        // 只有库存拥有者显式建库，查询和窗口打开都不能生成物品。
        public bool InitializeAuthority(uint actorId, out string error, LoadoutKit kit = null)
        {
            error = null;
            if (initialized)
            {
                if (IsAuthority && ActorId == actorId) return true;
                return Fail("库存身份已绑定。", out error);
            }

            if (slots == null || slots.Length != LoadoutSlots.All.Count) return Fail("角色控制器需要配置十个槽位。", out error);
            var candidate = new Dictionary<LoadoutSlotId, LoadoutSlotEndpoint>();
            var controllerIds = new HashSet<BackpackContainerController>();
            var itemIds = new HashSet<string>(StringComparer.Ordinal);
            var endpointIds = new HashSet<string>(StringComparer.Ordinal);
            string instanceId = "loadout@" + Guid.NewGuid().ToString("N");
            foreach (RoleSlotConfiguration slot in slots)
            {
                if (slot == null || !LoadoutSlots.IsKnown(slot.slotId) || candidate.ContainsKey(slot.slotId) || slot.rule == null)
                    return Fail("槽位编号重复、无效或未配置标签规则。", out error);
                LoadoutSlotEndpoint endpoint;
                if (slot.slotId.HasStorage())
                {
                    if (slot.containerController == null || !controllerIds.Add(slot.containerController))
                        return Fail("四个容器槽需要各自独立的容器控制器。", out error);
                    if (!slot.containerController.TryPrepareBody(slot, kit, out endpoint, out error)) return false;
                    if (!endpoint.CanAttachRole(this)) return Fail("容器控制器已经被其他角色占用。", out error);
                    BackpackContainerData storage = endpoint.Item?.Storage;
                    if (storage != null)
                    {
                        if (!endpointIds.Add(storage.Id))
                            return Fail("储物容器和槽位的实例编号必须唯一。", out error);
                        foreach (ItemDisplayData stored in storage.Items)
                            if (!itemIds.Add(stored.Id)) return Fail("容器内容存在重复物品实例编号。", out error);
                    }
                }
                else
                {
                    ItemDisplayData item = kit?.Items[slot.slotId];
                    if (kit == null && slot.initialItem)
                    {
                        string suffix = string.IsNullOrWhiteSpace(slot.initialItemId) ? "item" : slot.initialItemId;
                        item = slot.initialItem.Create(instanceId + "/" + slot.slotId + "/" + suffix, Vector2Int.zero);
                    }
                    endpoint = new LoadoutSlotEndpoint(instanceId + "/slot/" + slot.slotId, slot.rule, item,
                        () => this != null && isActiveAndEnabled);
                }
                if (!endpointIds.Add(endpoint.Id)) return Fail("槽位实例编号必须唯一。", out error);
                if (endpoint.Item != null)
                {
                    if (!itemIds.Add(endpoint.Item.Id)) return Fail("角色槽位存在重复物品实例编号。", out error);
                    var configured = endpoint.Capture(slot.rule);
                    if (!LoadoutOperations.Validate(configured, configured.Items, out error)) return false;
                }
                candidate.Add(slot.slotId, endpoint);
            }
            // 全部配置及初始内容通过后，才变更共享容器槽的归属和规则。
            foreach (RoleSlotConfiguration slot in slots)
            {
                LoadoutSlotEndpoint endpoint = candidate[slot.slotId];
                endpoint.AttachRole(this, slot.rule);
                if (slot.slotId.HasStorage()) slot.containerController.Bind(endpoint);
                endpoints.Add(slot.slotId, endpoint);
            }
            ActorId = actorId;
            if (kit != null) selectedWeaponSlot = kit.Selection;
            IsAuthority = initialized = true;
            return true;
        }
        // 读取可参与库存事务的装备端点。
        public ILoadoutEndpoint GetSlot(LoadoutSlotId id) => GetRoleSlot(id);

        // 读取拥有显示版本的角色槽，初始化失败时返回空。
        internal LoadoutSlotEndpoint GetRoleSlot(LoadoutSlotId id)
        {
            if (!initialized || !endpoints.TryGetValue(id, out LoadoutSlotEndpoint endpoint)) return null;
            return endpoint;
        }
        private static bool Fail(string message, out string error) { error = message; return false; }
    }
}
