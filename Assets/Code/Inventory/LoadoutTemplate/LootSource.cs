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
    }

    /// <summary>角色销毁后仍持有原物品和储物关联的战利品源。</summary>
    public sealed class LootSource
    {
        private enum SourceKind { Loot, Ground, Warehouse }
        private readonly SourceKind kind;
        private readonly List<LootSection> sections = new List<LootSection>();
        private readonly Dictionary<string, ILoadoutEndpoint> endpoints = new Dictionary<string, ILoadoutEndpoint>(StringComparer.Ordinal);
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
            CreateGrid(SourceKind.Ground, "ground@" + Guid.NewGuid().ToString("N"), 0, Array.Empty<InventoryEntry>(), 6);

        internal static LootSource CreateReplica(string id, int revision, bool withdrawalOnly) =>
            withdrawalOnly ? new LootSource(SourceKind.Loot, LootAccessPolicy.WithdrawalOnly, id, revision)
                : new LootSource(SourceKind.Ground, LootAccessPolicy.ReadWrite, id, revision);

        // 场景物资与尸体散装装备共用装箱布局。容器本体另列成区。
        internal bool TryAddPacked(LootSectionKind kind, List<InventoryEntry> items, out string error)
        {
            if (EquipmentRectanglePacking.TryPack(items, out var size, out var packed, out error))
                return packed.Count == 0 || TryAddGrid(kind, size, packed, out error);

            // 精确装箱耗尽预算时按原顺序逐件分区。来源尚未激活，整批成功前不能取走任何物品。
            string reason = error;
            foreach (var item in items)
            {
                var entry = item.Place(Vector2Int.zero, item.OriginalSize.x > LoadoutGrid.MaxColumns);
                if (entry.Size.x > LoadoutGrid.MaxColumns || entry.Size.x < 1 || entry.Size.y < 1 ||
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

        private bool TryAddGrid(LootSectionKind kind, Vector2Int size, IReadOnlyList<InventoryEntry> packed,
            out string error)
        {
            if (!LoadoutGrid.TryRectangle(size, out var cells, out error)) return false;
            if (!BackpackContainerData.TryCreate(Id + "/grid/" + sections.Count, ContainerKind.None, null, cells,
                packed, out var grid, out error)) return false;
            Add(kind, grid);
            return true;
        }

        internal static LootSource CreateWarehouse(IEnumerable<InventoryEntry> items, int rows) =>
            CreateGrid(SourceKind.Warehouse, "warehouse@" + Guid.NewGuid().ToString("N"), 0, items, rows);

        private static LootSource CreateGrid(SourceKind kind, string id, int revision, IEnumerable<InventoryEntry> items, int rows)
        {
            if (!LoadoutGrid.TryRectangle(new Vector2Int(LoadoutGrid.MaxColumns, rows), out var cells, out string error) ||
                !BackpackContainerData.TryCreate(id + "/grid", ContainerKind.None, null, cells, items,
                out var data, out error, rejectContainers: kind == SourceKind.Ground)) throw new InvalidOperationException(error);
            var source = new LootSource(kind, LootAccessPolicy.ReadWrite, id, revision);
            source.Add(LootSectionKind.FixedGrid, data);
            source.Activate();
            return source;
        }

        // 本体端点用来源和实例号寻址。原储物编号保留给拾取后的角色内格。
        internal bool TryPrepareSection(InventoryEntry item, out LootSection section, out string error,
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
        // 仓库内部只有一张平面网格，使用者不依赖地面战利品的分区顺序。
        internal LootEndpoint WarehouseGrid => IsWarehouse ? sections[0].GridEndpoint
            : throw new InvalidOperationException("当前来源不是仓库页。");
        public bool IsEmpty
        {
            get
            {
                if (!IsActive) return true;
                foreach (LootSection section in sections)
                    if (section.GridEndpoint.IsReady && section.GridEndpoint.Items.Count != 0 ||
                        section.BodyEndpoint?.HasBody == true) return false;
                return true;
            }
        }
        public event Action Changed;
        internal void Add(LootSectionKind kind, BackpackContainerData data, InventoryEntry body = null)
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
        internal void Activate() => IsActive = true;
        internal ILoadoutEndpoint FindActive(string id) =>
            IsActive && id != null && endpoints.TryGetValue(id, out var endpoint) ? endpoint : null;

        internal bool Owns(ILoadoutEndpoint endpoint) => endpoint is LootEndpoint loot && FindActive(loot.Id) == loot;
        internal void Bump() { Revision++; }
        internal void Publish()
        {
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
        private InventoryEntry body;
        private readonly bool isBody;
        private readonly object address = new object();
        internal InventoryEntry Body => body;
        internal BackpackContainerData Data => data;
        internal LootEndpoint(LootSource owner, BackpackContainerData data, string id = null)
        { this.owner = owner; this.data = data; Id = id ?? data.Id; }
        internal LootEndpoint(LootSource owner, InventoryEntry body, string id = null)
        { this.owner = owner; this.body = body.At(Vector2Int.zero); isBody = true; Id = id ?? owner.Id + "/body/" + (int)body.ContainerType; }
        public object EventSource => address;
        internal bool HasBody => body != null;
        internal bool IsReady => owner.IsActive && owner.Owns(this) && (ParentBody == null || ParentBody.HasBody);
        (string id, int revision, int contents, bool ready) IRoleDisplayEndpoint.DisplayVersion =>
            (Id, owner.Revision, body?.Storage?.Revision ?? 0, IsReady);
        internal IReadOnlyList<InventoryEntry> Items => isBody
            ? body == null ? Array.Empty<InventoryEntry>() : new[] { body }
            : ParentBody != null && !ParentBody.HasBody ? Array.Empty<InventoryEntry>() : data.Items;
        public ContainerSnapshot Snapshot => new ContainerSnapshot(Id, isBody ? body?.ContainerType ?? ContainerKind.None : data.Kind,
            isBody ? body?.Definition.Icon : data.Icon, Items, data?.ValidCells, EventSource, owner.Revision, isSlot: isBody,
            rejectContainers: !isBody && data.RejectContainers, isReady: IsReady,
            withdrawalOnly: owner.AccessPolicy == LootAccessPolicy.WithdrawalOnly, isWarehouse: owner.IsWarehouse,
            isGround: owner.IsGround);
        public bool TryPrepare(IReadOnlyList<InventoryEntry> items, out object prepared, out string error)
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
    }

    public sealed partial class RoleInventory
    {
        // 战场先登记不可见的空来源。只有全部可掉落装备装箱、清槽都通过后才激活。
        public bool TryTransferCorpseLoot(LootSource source, out string error)
        {
            if (!CanStartRuntime(out error)) return false;
            if (source == null || source.IsActive || source.Sections.Count != 0 ||
                source.AccessPolicy != LootAccessPolicy.WithdrawalOnly)
                return Fail("遗物需要尚未启用的空来源。", out error);
            if (!CommitCoordinator.TryEnter(out var transaction, out var failure))
                return Fail(failure.Reason, out error);
            using (transaction)
            {
                var before = CaptureStateVersion(source);
                var prepared = new PreparedLoadoutOperation();
                var equipment = new List<InventoryEntry>();
                // 保留原来的打包顺序。保险箱从不参加移交，口袋只交付内格。
                foreach (var id in LoadoutSlots.All)
                {
                    var layout = id.Layout();
                    if (!layout.Loot.HasValue) continue;
                    var slot = GetRoleSlot(id);
                    if (slot.Item == null) continue;
                    if (layout.Loot == LootSectionKind.Equipment) equipment.Add(slot.Item);
                    if (!prepared.TryWrite(slot, Array.Empty<InventoryEntry>(), out failure))
                        return Fail(failure.Reason, out error);
                }
                if (!source.TryAddPacked(LootSectionKind.Equipment, equipment, out error)) return false;
                foreach (var id in LoadoutSlots.All)
                {
                    var layout = id.Layout();
                    if (!layout.IsLootStorage) continue;
                    var item = GetRoleSlot(id).Item;
                    if (item?.Storage != null) source.Add(layout.Loot.Value, item.Storage, layout.DropBody ? item : null);
                }
                if (!CommitCoordinator.TryCommit(prepared, LoadoutOperationChannel.System, before,
                    source, out var commit, out failure, completeModel: () =>
                    {
                        consumableReservations.Clear();
                        source.Activate();
                    })) return Fail(failure.Reason, out error);
                PublishRuntimeTransaction(commit, source.Publish);
                return true;
            }
        }
    }
}
