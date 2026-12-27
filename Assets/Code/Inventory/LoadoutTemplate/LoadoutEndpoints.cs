using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>只读端点快照。EventSource 仅用于定向事件路由。</summary>
    public sealed class ContainerSnapshot
    {
        public ContainerSnapshot(string id, ContainerKind kind, Sprite icon,
            IEnumerable<InventoryEntry> items = null, IEnumerable<Vector2Int> validCells = null,
            object eventSource = null, int revision = 0, bool isSlot = false,
            LoadoutSlotRule rule = null, bool rejectContainers = true, bool isReady = true, bool withdrawalOnly = false,
            bool isWarehouse = false, bool isGround = false, ulong[] reserved = null)
        {
            Id = id ?? string.Empty; Kind = kind; Icon = icon; EventSource = eventSource;
            Reserved = reserved;
            WithdrawalOnly = withdrawalOnly; IsWarehouse = isWarehouse; IsGround = isGround; Revision = revision; IsSlot = isSlot;
            Rule = rule; RejectContainers = rejectContainers; IsReady = isReady;
            Items = items == null ? Array.Empty<InventoryEntry>() : new List<InventoryEntry>(items).AsReadOnly();
            ValidCells = validCells == null ? null : new List<Vector2Int>(validCells).AsReadOnly();
        }
        public string Id { get; }
        public ContainerKind Kind { get; }
        public Sprite Icon { get; }
        public IReadOnlyList<InventoryEntry> Items { get; }
        public IReadOnlyList<Vector2Int> ValidCells { get; }
        public object EventSource { get; }
        public int Revision { get; }
        public bool IsSlot { get; }
        public LoadoutSlotRule Rule { get; }
        public bool RejectContainers { get; }
        public bool IsReady { get; }
        internal ulong[] Reserved { get; }
        public bool WithdrawalOnly { get; }
        public bool IsWarehouse { get; }
        public bool IsGround { get; }
    }

    // 用于角色窗口与转移查找，读取端点实例和版本无需复制整份内容。
    internal interface IRoleDisplayEndpoint : ILoadoutEndpoint
    {
        (string id, int revision, int contents, bool ready) DisplayVersion { get; }
    }

    internal interface ILoadoutEndpoint
    {
        object EventSource { get; }
        ContainerSnapshot Snapshot { get; }
        bool TryPrepare(IReadOnlyList<InventoryEntry> items, out object prepared, out string error);
        void Commit(object prepared);
    }

    // 装备槽的身份不随穿戴物变化。只有事务和接收完整副本时能写入。
    internal sealed class LoadoutSlotEndpoint : IRoleDisplayEndpoint
    {
        private readonly RoleInventory inventory;
        internal readonly string Id;
        internal readonly LoadoutSlotId SlotId;
        internal readonly LoadoutSlotRule Rule;
        internal int Revision { get; private set; }
        internal InventoryEntry Item { get; private set; }
        internal bool IsAvailable => inventory.IsActive;
        internal bool IsReserved => inventory.IsReserved(Item?.RuntimeItem);
        internal ulong[] CaptureReservations() => inventory.CaptureReservations();
        internal readonly StorageEndpoint Storage;

        internal LoadoutSlotEndpoint(LoadoutSetup.Slot slot, string id, InventoryEntry item,
            RoleInventory inventory, bool visibleOnly = false)
        {
            Id = id;
            SlotId = slot.Id;
            Rule = slot.Rule;
            if (!visibleOnly && SlotId.HasStorage()) Storage = new StorageEndpoint(this);
            Item = item?.At(Vector2Int.zero);
            this.inventory = inventory;
        }

        public object EventSource { get; } = new object();
        public (string id, int revision, int contents, bool ready) DisplayVersion =>
            (Id, Revision, Item?.Storage?.Revision ?? 0, IsAvailable);
        // 空槽和交换后的候选物都服从槽位本身的类别。
        public ContainerSnapshot Snapshot => new ContainerSnapshot(Id, SlotId.Layout().Container,
            Item?.Definition.Icon, Item == null ? Array.Empty<InventoryEntry>() : new[] { Item }, eventSource: EventSource,
            revision: Revision, isSlot: true, rule: Rule, rejectContainers: false, isReady: IsAvailable, reserved: CaptureReservations());

        // 装备槽始终可寻址，只有穿着容器时才有可写的内格编号。
        internal ILoadoutEndpoint Resolve(string id) =>
            Id == id ? this : Storage?.Container is { } bag && bag.Id == id ? Storage : null;

        internal void AdvanceShotRevision() => Revision++;
        internal void Restore(InventoryEntry item, int version, int gridVersion)
        {
            Item = item;
            Revision = version;
            if (Storage != null) Storage.Revision = gridVersion;
        }

        public bool TryPrepare(IReadOnlyList<InventoryEntry> items, out object prepared, out string error)
        {
            prepared = null;
            if (!LoadoutOperations.Validate(Snapshot, items, out error)) return false;
            prepared = items.Count == 0 ? null : items[0].At(Vector2Int.zero);
            return true;
        }

        public void Commit(object prepared)
        {
            Item = (InventoryEntry)prepared;
            Revision++;
            if (Storage != null) Storage.Revision++;
        }
    }

    // 入口属于装备槽，内容属于当前穿戴的物品。整包交换只需替换本体，内格和其中的物品一起移动。
    internal sealed class StorageEndpoint : IRoleDisplayEndpoint
    {
        internal readonly LoadoutSlotEndpoint Body;
        private readonly string emptyId;
        internal int Revision { get; set; }

        internal StorageEndpoint(LoadoutSlotEndpoint body)
        {
            Body = body;
            emptyId = Body.Id + "/empty";
        }

        internal BackpackContainerData Container => Body.Item?.Storage;
        internal string BodyName => Body.Item.Definition.DisplayName;
        private bool Ready => Container != null && Body.IsAvailable;
        public object EventSource { get; } = new object();
        public (string id, int revision, int contents, bool ready) DisplayVersion =>
            (Container?.Id ?? emptyId, Revision, 0, Ready);
        public ContainerSnapshot Snapshot => Container == null
            ? new ContainerSnapshot(emptyId, Body.SlotId.Layout().Container, null, validCells: Array.Empty<Vector2Int>(),
                eventSource: EventSource, revision: Revision, isReady: false)
            : new ContainerSnapshot(Container.Id, Container.Kind, Container.Icon, Container.Items, Container.ValidCells,
                EventSource, Revision, rejectContainers: Container.RejectContainers, isReady: Ready, reserved: Body.CaptureReservations());

        public bool TryPrepare(IReadOnlyList<InventoryEntry> items, out object prepared, out string error)
        {
            prepared = null;
            if (!Ready) { error = "容器当前不可用。"; return false; }
            if (!Container.TryPrepare(items, out var contents, out error)) return false;
            prepared = contents;
            return true;
        }

        public void Commit(object prepared)
        {
            Container.Commit((BackpackContainerData.PreparedContents)prepared);
            Revision++;
        }
    }
}
