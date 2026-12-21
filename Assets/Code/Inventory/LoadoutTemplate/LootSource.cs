using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 战利品协议使用的稳定分区编号。
    public enum LootSectionKind { Equipment = 0, ChestRig = 1, Pocket = 2, Backpack = 3, FixedGrid = 4 }
    public enum LootAccessPolicy { WithdrawalOnly, ReadWrite }

    /// <summary>顺序展示入口。本体与储物共用独立数据，不引用死亡角色组件。</summary>
    public sealed class LootSection
    {
        internal LootSection(LootSectionKind kind, LootEndpoint grid, LootEndpoint body = null)
        { Kind = kind; GridEndpoint = grid; BodyEndpoint = body; }
        public LootSectionKind Kind { get; }
        internal LootEndpoint GridEndpoint { get; }
        internal LootEndpoint BodyEndpoint { get; }
        public ILoadoutEndpoint Grid => GridEndpoint;
        public ILoadoutEndpoint Body => BodyEndpoint;
    }

    /// <summary>角色销毁后仍持有原物品和储物关联的战利品源。</summary>
    public sealed class LootSource
    {
        private readonly List<LootSection> sections = new List<LootSection>();
        private readonly Dictionary<string, ILoadoutEndpoint> endpoints = new Dictionary<string, ILoadoutEndpoint>(StringComparer.Ordinal);
        internal RoleLoadoutController PreparedOwner;
        internal readonly Dictionary<ILoadoutEndpoint, ContainerSnapshot> PreparedSlots = new Dictionary<ILoadoutEndpoint, ContainerSnapshot>();
        internal readonly Dictionary<BackpackContainerData, int> PreparedStorages = new Dictionary<BackpackContainerData, int>();
        public string Id { get; }
        public int Revision { get; private set; }
        public LootAccessPolicy AccessPolicy { get; }
        public LootSource(LootAccessPolicy accessPolicy = LootAccessPolicy.WithdrawalOnly)
            : this(accessPolicy, "loot@" + Guid.NewGuid().ToString("N"), 0) { }
        private LootSource(LootAccessPolicy accessPolicy, string id, int revision)
        {
            if (accessPolicy != LootAccessPolicy.WithdrawalOnly && accessPolicy != LootAccessPolicy.ReadWrite)
                throw new ArgumentOutOfRangeException(nameof(accessPolicy));
            AccessPolicy = accessPolicy;
            Id = id;
            Revision = revision;
            Sections = sections.AsReadOnly();
        }

        // 地面允许放下整个背包。背包内部仍按原网格规则禁止容器嵌套。
        public static LootSource CreateGround() =>
            CreateGround("ground@" + Guid.NewGuid().ToString("N"), 0, Array.Empty<ItemDisplayData>());

        internal static LootSource CreateGround(string id, int revision, IEnumerable<ItemDisplayData> items, int rows = 6)
        {
            var cells = new List<Vector2Int>();
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < BackpackContainerData.MaxColumns; x++)
                    cells.Add(new Vector2Int(x, y));
            if (!BackpackContainerData.TryCreate(id + "/grid", ContainerKind.None, null, cells, items,
                out var data, out string error, rejectContainers: false)) throw new InvalidOperationException(error);
            var source = new LootSource(LootAccessPolicy.ReadWrite, id, revision);
            source.Add(LootSectionKind.FixedGrid, data);
            source.Activate();
            return source;
        }
        public bool IsActive { get; private set; }
        public IReadOnlyList<LootSection> Sections { get; }
        internal IReadOnlyList<ItemDisplayData> GroundItems => sections[0].GridEndpoint.Items;
        public bool IsEmpty
        {
            get
            {
                foreach (LootSection section in sections)
                    if (section.GridEndpoint.IsReady && section.GridEndpoint.Items.Count != 0 ||
                        section.BodyEndpoint?.HasBody == true) return false;
                return true;
            }
        }
        public event Action Changed;
        internal void Add(LootSectionKind kind, BackpackContainerData data, ItemDisplayData body = null)
        {
            if (AccessPolicy == LootAccessPolicy.ReadWrite && (kind != LootSectionKind.FixedGrid || body != null))
                throw new ArgumentException("可写战利品源只允许固定网格。");
            var grid = new LootEndpoint(this, data);
            LootEndpoint bodyEndpoint = body == null ? null : new LootEndpoint(this, body);
            if (bodyEndpoint != null) grid.ParentBody = bodyEndpoint;
            sections.Add(new LootSection(kind, grid, bodyEndpoint));
            endpoints.Add(grid.Id, grid);
            if (bodyEndpoint != null) endpoints.Add(bodyEndpoint.Id, bodyEndpoint);
        }
        internal void Activate() { IsActive = true; PreparedOwner = null; PreparedSlots.Clear(); PreparedStorages.Clear(); }
        public bool TryGetEndpoint(string id, out ILoadoutEndpoint endpoint)
        { endpoint = null; return id != null && endpoints.TryGetValue(id, out endpoint); }
        internal bool Owns(ILoadoutEndpoint endpoint) => endpoint is LootEndpoint loot &&
            endpoints.TryGetValue(loot.Id, out var registered) && ReferenceEquals(registered, loot);
        internal void Bump() { Revision++; }
        internal void Publish()
        {
            foreach (ILoadoutEndpoint endpoint in endpoints.Values)
                try { endpoint.PublishChanged(); } catch (Exception exception) { Debug.LogException(exception); }
            if (Changed != null) foreach (Action subscriber in Changed.GetInvocationList())
                try { subscriber(); } catch (Exception exception) { Debug.LogException(exception); }
        }
    }

    internal sealed class LootEndpoint : IRoleDisplayEndpoint
    {
        private readonly LootSource owner;
        internal LootEndpoint ParentBody;
        private readonly BackpackContainerData data;
        internal readonly string Id;
        private ItemDisplayData body;
        private readonly bool isBody;
        private readonly object address = new object();
        internal LootEndpoint(LootSource owner, BackpackContainerData data)
        { this.owner = owner; this.data = data; Id = data.Id; }
        internal LootEndpoint(LootSource owner, ItemDisplayData body)
        { this.owner = owner; this.body = body.At(Vector2Int.zero); isBody = true; Id = owner.Id + "/body/" + (int)body.ContainerType; }
        public object EventSource => address;
        internal bool HasBody => body != null;
        internal bool IsReady => owner.IsActive && (ParentBody == null || ParentBody.HasBody);
        (string id, int revision, int contents, bool ready) IRoleDisplayEndpoint.DisplayVersion =>
            (Id, owner.Revision, body?.Storage?.Revision ?? 0, IsReady);
        internal IReadOnlyList<ItemDisplayData> Items => isBody
            ? body == null ? Array.Empty<ItemDisplayData>() : new[] { body }
            : ParentBody != null && !ParentBody.HasBody ? Array.Empty<ItemDisplayData>() : data.Items;
        public ContainerSnapshot Snapshot => new ContainerSnapshot(Id, isBody ? body?.ContainerType ?? ContainerKind.None : data.Kind,
            isBody ? body?.Icon : data.Icon, Items, data?.ValidCells, EventSource, owner.Revision, isSlot: isBody,
            rejectContainers: !isBody && data.RejectContainers, isReady: IsReady, withdrawalOnly: owner.AccessPolicy == LootAccessPolicy.WithdrawalOnly);
        public bool TryPrepare(IReadOnlyList<ItemDisplayData> items, out object prepared, out string error)
        {
            prepared = null; error = null;
            // 战利品本体只允许被取走；不会在此端点生成或换入新实例。
            if (isBody)
            {
                if (items.Count != 0) { error = "战利品容器本体只允许取走。"; return false; }
                return true;
            }
            if (!data.TryPrepare(items, out BackpackContainerData.PreparedContents contents, out error)) return false;
            prepared = contents; return true;
        }
        public void Commit(object prepared)
        { if (isBody) body = null; else data.Commit((BackpackContainerData.PreparedContents)prepared); owner.Bump(); }
        // 分区变更由 LootSource 在整个事务提交后统一发布。
        public void PublishChanged() { }
    }

    public sealed partial class RoleLoadoutController
    {
        /// <summary>仅准备；生成实体失败时角色库存没有变化。</summary>
        public bool TryPrepareCorpseLoot(out LootSource source, out string error)
        {
            source = null;
            if (!CanStartRuntime(out error)) return false;
            var candidate = new LootSource { PreparedOwner = this };
            var equipment = new List<ItemDisplayData>();
            foreach (LoadoutSlotId id in LoadoutSlots.All)
            {
                var layout = id.Layout();
                if (!layout.Loot.HasValue) continue;
                ILoadoutEndpoint endpoint = GetSlot(id);
                ContainerSnapshot snapshot = endpoint.Snapshot;
                candidate.PreparedSlots.Add(endpoint, snapshot);
                foreach (ItemDisplayData item in snapshot.Items)
                {
                    if (layout.Loot == LootSectionKind.Equipment) equipment.Add(item);
                    else if (item.Storage != null) candidate.PreparedStorages.Add(item.Storage, item.Storage.Revision);
                }
            }
            if (!EquipmentRectanglePacking.TryPack(equipment, out Vector2Int size, out List<ItemDisplayData> packed, out error)) return false;
            var cells = new List<Vector2Int>();
            for (int y = 0; y < size.y; y++) for (int x = 0; x < size.x; x++) cells.Add(new Vector2Int(x, y));
            if (!BackpackContainerData.TryCreate(candidate.Id + "/equipment", ContainerKind.None, null, cells, packed,
                out BackpackContainerData grid, out error)) return false;
            candidate.Add(LootSectionKind.Equipment, grid);
            foreach (LoadoutSlotId id in LoadoutSlots.All)
            {
                var layout = id.Layout();
                if (!layout.IsLootStorage) continue;
                var item = GetRoleSlot(id).Item;
                if (item?.Storage != null) candidate.Add(layout.Loot.Value, item.Storage, layout.DropBody ? item : null);
            }
            source = candidate; return true;
        }

        /// <summary>预检全部版本后一次提交；提交后广播异常不改变成功结果。</summary>
        public bool CommitCorpseLoot(LootSource source, out string error)
        {
            error = null;
            if (source == null || source.IsActive || !ReferenceEquals(source.PreparedOwner, this))
                return Fail("尸体战利品准备令牌无效。", out error);
            if (!CommitCoordinator.TryEnter(out IDisposable transaction, out LoadoutFailure failure))
                return Fail(failure.Reason, out error);
            using var transactionScope = transaction;
            LoadoutCommitRecord commit = null;
            try
            {
                LoadoutStateVersion before = CaptureStateVersion(source);
                var states = new Dictionary<ILoadoutEndpoint, object>();
                var candidates = new Dictionary<ILoadoutEndpoint, List<ItemDisplayData>>();
                var dependencies = new Dictionary<ILoadoutEndpoint, LoadoutRuleSnapshot>();
                foreach (var entry in source.PreparedSlots)
                {
                    ContainerSnapshot current = entry.Key.Snapshot;
                    if (current.Id != entry.Value.Id || current.Revision != entry.Value.Revision
                        || current.Revision == int.MaxValue)
                        return Fail("角色库存已变化，尸体战利品需要重新准备。", out error);
                    dependencies.Add(entry.Key, LoadoutRuleSnapshot.CaptureEndpoint(entry.Key, current));
                    if (!entry.Key.TryPrepare(Array.Empty<ItemDisplayData>(), out object empty, out error)) return false;
                    states.Add(entry.Key, empty);
                    candidates.Add(entry.Key, new List<ItemDisplayData>());
                }
                foreach (RoleSlotConfiguration configuration in slots)
                {
                    if (!configuration.slotId.Layout().IsLootStorage) continue;
                    ILoadoutEndpoint grid = configuration.containerController;
                    ContainerSnapshot current = grid.Snapshot;
                    if (current.Revision == int.MaxValue)
                        return Fail("角色储物网格版本已达到上限。", out error);
                    dependencies.Add(grid, LoadoutRuleSnapshot.CaptureEndpoint(grid, current));
                }
                foreach (var entry in source.PreparedStorages)
                    if (entry.Key.Revision != entry.Value) return Fail("角色储物内容已变化。", out error);
                var prepared = new PreparedLoadoutOperation(candidates, states, dependencies);

                // 安全箱从未纳入候选。清空角色端点、激活新归属并推进角色版本后才发布。
                if (!CommitCoordinator.TryCommit(prepared, CreateOperationKey(LoadoutOperationChannel.System), before,
                    source, out commit, out failure, completeModel: () =>
                    {
                        ClearRuntimeReservations();
                        source.Activate();
                    })) return Fail(failure.Reason, out error);
                PublishRuntimeTransaction(commit, () => prepared.PublishChanges(source));
                return true;
            }
            catch (Exception exception)
            {
                error = commit == null ? exception.Message : null;
                if (commit != null) Debug.LogException(exception, this);
                return commit != null;
            }
        }

        internal bool OwnsEndpoint(ILoadoutEndpoint endpoint)
        {
            foreach (RoleSlotConfiguration configuration in slots)
                if (ReferenceEquals(GetSlot(configuration.slotId), endpoint)
                    || (configuration.slotId.HasStorage() && ReferenceEquals(configuration.containerController, endpoint))) return true;
            return false;
        }
    }
}
