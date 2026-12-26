using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 战利品协议使用的稳定分区编号。
    public enum LootSectionKind { Equipment = 0, ChestRig = 1, Pocket = 2, Backpack = 3, FixedGrid = 4, GroundStorage = 5 }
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
        private enum SourceKind { Loot, Ground, Warehouse }
        private readonly SourceKind kind;
        private readonly List<LootSection> sections = new List<LootSection>();
        private readonly Dictionary<string, ILoadoutEndpoint> endpoints = new Dictionary<string, ILoadoutEndpoint>(StringComparer.Ordinal);
        internal RoleLoadoutController PreparedOwner;
        internal readonly Dictionary<ILoadoutEndpoint, ContainerSnapshot> PreparedSlots = new Dictionary<ILoadoutEndpoint, ContainerSnapshot>();
        internal readonly Dictionary<BackpackContainerData, int> PreparedStorages = new Dictionary<BackpackContainerData, int>();
        public string Id { get; }
        public int Revision { get; private set; }
        public LootAccessPolicy AccessPolicy { get; }
        internal bool IsWarehouse => kind == SourceKind.Warehouse;
        internal bool IsGround => kind == SourceKind.Ground;
        public LootSource(LootAccessPolicy accessPolicy = LootAccessPolicy.WithdrawalOnly)
            : this(SourceKind.Loot, accessPolicy, "loot@" + Guid.NewGuid().ToString("N"), 0) { }
        private LootSource(SourceKind kind, LootAccessPolicy accessPolicy, string id, int revision)
        {
            if (accessPolicy != LootAccessPolicy.WithdrawalOnly && accessPolicy != LootAccessPolicy.ReadWrite)
                throw new ArgumentOutOfRangeException(nameof(accessPolicy));
            this.kind = kind;
            AccessPolicy = accessPolicy;
            Id = id;
            Revision = revision;
            Sections = sections.AsReadOnly();
        }

        // 地面只为散物占格。整包落地时单独追加本体和内格。
        public static LootSource CreateGround() =>
            CreateGrid(SourceKind.Ground, "ground@" + Guid.NewGuid().ToString("N"), 0, Array.Empty<ItemDisplayData>(), 6);

        internal static LootSource CreateReplica(string id, int revision, bool withdrawalOnly) =>
            withdrawalOnly ? new LootSource(SourceKind.Loot, LootAccessPolicy.WithdrawalOnly, id, revision)
                : new LootSource(SourceKind.Ground, LootAccessPolicy.ReadWrite, id, revision);

        // 场景物资与尸体散装装备共用装箱布局。容器本体另列成区。
        internal bool TryAddPacked(LootSectionKind kind, List<ItemDisplayData> items, out string error)
        {
            if (EquipmentRectanglePacking.TryPack(items, out var size, out var packed, out error))
                return packed.Count == 0 || TryAddGrid(kind, size, packed, out error);

            // 精确装箱耗尽预算时按原顺序逐件分区。来源尚未激活，整批成功前不能取走任何物品。
            string reason = error;
            foreach (var item in items)
            {
                var entry = item.Place(Vector2Int.zero, item.OriginalSize.x > BackpackContainerData.MaxColumns);
                if (entry.Size.x > BackpackContainerData.MaxColumns || entry.Size.x < 1 || entry.Size.y < 1 ||
                    (long)entry.Size.x * entry.Size.y > 1024)
                {
                    error = $"{reason} 单件 {entry.Id} 仍超出网格限制。";
                    return false;
                }
                if (!TryAddGrid(kind, entry.Size, new[] { entry }, out error)) return false;
            }
            Debug.LogWarning($"战利品已按单件分区：{reason}");
            error = null;
            return true;
        }

        private bool TryAddGrid(LootSectionKind kind, Vector2Int size, IReadOnlyList<ItemDisplayData> packed,
            out string error)
        {
            var cells = new List<Vector2Int>(size.x * size.y);
            for (int y = 0; y < size.y; y++)
            for (int x = 0; x < size.x; x++) cells.Add(new Vector2Int(x, y));
            if (!BackpackContainerData.TryCreate(Id + "/grid/" + sections.Count, ContainerKind.None, null, cells,
                packed, out var grid, out error)) return false;
            Add(kind, grid);
            return true;
        }

        internal static LootSource CreateWarehouse(IEnumerable<ItemDisplayData> items, int rows) =>
            CreateGrid(SourceKind.Warehouse, "warehouse@" + Guid.NewGuid().ToString("N"), 0, items, rows);

        private static LootSource CreateGrid(SourceKind kind, string id, int revision, IEnumerable<ItemDisplayData> items, int rows)
        {
            var cells = new List<Vector2Int>();
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < BackpackContainerData.MaxColumns; x++)
                    cells.Add(new Vector2Int(x, y));
            if (!BackpackContainerData.TryCreate(id + "/grid", ContainerKind.None, null, cells, items,
                out var data, out string error, rejectContainers: kind == SourceKind.Ground)) throw new InvalidOperationException(error);
            var source = new LootSource(kind, LootAccessPolicy.ReadWrite, id, revision);
            source.Add(LootSectionKind.FixedGrid, data);
            source.Activate();
            return source;
        }

        // 本体端点用来源和实例号寻址。原储物编号保留给拾取后的角色内格。
        internal bool TryPrepareSection(ItemDisplayData item, out LootSection section, out string error,
            LootSectionKind kind = LootSectionKind.GroundStorage)
        {
            section = null;
            if (IsWarehouse || item.Storage == null || item.Count != 1 || item.ContainerType == ContainerKind.None ||
                item.Storage.Kind != item.ContainerType || !item.Storage.RejectContainers || string.IsNullOrWhiteSpace(item.Id))
            {
                error = "地面容器缺少有效的储物实例。";
                return false;
            }
            var body = new LootEndpoint(this, item, Id + "/body/" + item.Id);
            var grid = new LootEndpoint(this, item.Storage, Id + "/item/" + item.Id) { ParentBody = body };
            if (endpoints.ContainsKey(body.Id) || endpoints.ContainsKey(grid.Id))
            {
                error = "地面容器编号重复。";
                return false;
            }
            section = new LootSection(kind, grid, body);
            error = null;
            return true;
        }

        // 落地追加、拾取移除、交换原位替换。事务对外发布前，本体和内格一起交接。
        internal void SetStorageSection(LootEndpoint previousBody, LootSection replacement)
        {
            int index = sections.Count;
            if (previousBody != null)
            {
                index = sections.FindIndex(part => part.BodyEndpoint == previousBody);
                endpoints.Remove(previousBody.Id);
                endpoints.Remove(sections[index].GridEndpoint.Id);
                sections.RemoveAt(index);
            }
            if (replacement == null) return;
            sections.Insert(index, replacement);
            endpoints.Add(replacement.BodyEndpoint.Id, replacement.BodyEndpoint);
            endpoints.Add(replacement.GridEndpoint.Id, replacement.GridEndpoint);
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
            if (body != null)
            {
                if (!TryPrepareSection(body, out var part, out string error, kind)) throw new ArgumentException(error);
                SetStorageSection(null, part);
                return;
            }
            var grid = new LootEndpoint(this, data);
            sections.Add(new LootSection(kind, grid));
            endpoints.Add(grid.Id, grid);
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
        internal ItemDisplayData Body => body;
        internal BackpackContainerData Data => data;
        internal LootEndpoint(LootSource owner, BackpackContainerData data, string id = null)
        { this.owner = owner; this.data = data; Id = id ?? data.Id; }
        internal LootEndpoint(LootSource owner, ItemDisplayData body, string id = null)
        { this.owner = owner; this.body = body.At(Vector2Int.zero); isBody = true; Id = id ?? owner.Id + "/body/" + (int)body.ContainerType; }
        public object EventSource => address;
        internal bool HasBody => body != null;
        internal bool IsReady => owner.IsActive && owner.Owns(this) && (ParentBody == null || ParentBody.HasBody);
        (string id, int revision, int contents, bool ready) IRoleDisplayEndpoint.DisplayVersion =>
            (Id, owner.Revision, body?.Storage?.Revision ?? 0, IsReady);
        internal IReadOnlyList<ItemDisplayData> Items => isBody
            ? body == null ? Array.Empty<ItemDisplayData>() : new[] { body }
            : ParentBody != null && !ParentBody.HasBody ? Array.Empty<ItemDisplayData>() : data.Items;
        public ContainerSnapshot Snapshot => new ContainerSnapshot(Id, isBody ? body?.ContainerType ?? ContainerKind.None : data.Kind,
            isBody ? body?.Icon : data.Icon, Items, data?.ValidCells, EventSource, owner.Revision, isSlot: isBody,
            rejectContainers: !isBody && data.RejectContainers, isReady: IsReady,
            withdrawalOnly: owner.AccessPolicy == LootAccessPolicy.WithdrawalOnly, isWarehouse: owner.IsWarehouse,
            isGround: owner.IsGround);
        public bool TryPrepare(IReadOnlyList<ItemDisplayData> items, out object prepared, out string error)
        {
            prepared = null; error = null;
            if (!IsReady) { error = "战利品分区已失效。"; return false; }
            // 地面主格收到整包时只新增分区，原有散物保持不变。其他战利品本体仍然只准取走。
            if (isBody)
            {
                if (items.Count == 0) return true;
                if (!owner.IsGround) { error = "战利品容器本体只允许取走。"; return false; }
                if (items.Count != 1 || items[0].ContainerType != body.ContainerType)
                { error = "只能交换同类容器。"; return false; }
            }
            if (isBody || owner.IsGround && data.Kind == ContainerKind.None && items.Count == 1 && items[0].IsContainer)
            {
                if (!owner.TryPrepareSection(items[0], out var section, out error)) return false;
                prepared = section;
                return true;
            }
            if (!data.TryPrepare(items, out BackpackContainerData.PreparedContents contents, out error)) return false;
            prepared = contents; return true;
        }
        public void Commit(object prepared)
        {
            if (isBody)
            {
                // 尸体只允许取走，必须连同内格端点一起注销，后续同步不能再读到已被捡走的背包。
                owner.SetStorageSection(this, (LootSection)prepared);
                body = null;
            }
            else if (prepared is LootSection section) owner.SetStorageSection(null, section);
            else data.Commit((BackpackContainerData.PreparedContents)prepared);
            owner.Bump();
        }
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
            if (!candidate.TryAddPacked(LootSectionKind.Equipment, equipment, out error)) return false;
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
