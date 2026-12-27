using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>只读端点快照。EventSource 仅用于定向事件路由。</summary>
    public sealed class ContainerSnapshot
    {
        internal ContainerSnapshot(string id, ContainerKind kind, Sprite icon,
            IReadOnlyList<InventoryEntry> items = null, BackpackContainerData storage = null,
            object eventSource = null, int revision = 0, bool isSlot = false,
            LoadoutSlotRule rule = null, bool rejectContainers = true, bool isReady = true, bool withdrawalOnly = false,
            bool isWarehouse = false, bool isGround = false, ulong[] reserved = null)
        {
            Id = id ?? string.Empty; Kind = kind; Icon = icon; EventSource = eventSource;
            Reserved = reserved;
            WithdrawalOnly = withdrawalOnly; IsWarehouse = isWarehouse; IsGround = isGround; Revision = revision; IsSlot = isSlot;
            Rule = rule; RejectContainers = rejectContainers; IsReady = isReady;
            // 只保存这一版只读条目和格形，不持有能继续提交的容器。
            Items = items ?? Array.Empty<InventoryEntry>();
            ValidCells = storage?.ValidCells ?? Array.Empty<Vector2Int>();
            Grid = storage?.Grid ?? (isSlot ? null : LoadoutGrid.Empty);
        }
        public string Id { get; }
        public ContainerKind Kind { get; }
        public Sprite Icon { get; }
        public IReadOnlyList<InventoryEntry> Items { get; }
        public IReadOnlyList<Vector2Int> ValidCells { get; }
        internal LoadoutGrid Grid { get; }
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

    internal interface ILoadoutEndpoint
    {
        object EventSource { get; }
        ContainerSnapshot Snapshot { get; }
        void Commit(object prepared);
    }

    // 装备槽的身份不随穿戴物变化。只有事务和接收完整副本时能写入。
    internal sealed class LoadoutSlotEndpoint : ILoadoutEndpoint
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

        public void Commit(object prepared)
        {
            Item = (InventoryEntry)prepared;
            Revision++;
            if (Storage != null) Storage.Revision++;
        }
    }

    // 入口属于装备槽，内容属于当前穿戴的物品。整包交换只需替换本体，内格和其中的物品一起移动。
    internal sealed class StorageEndpoint : ILoadoutEndpoint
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
        public ContainerSnapshot Snapshot => Container == null
            ? new ContainerSnapshot(emptyId, Body.SlotId.Layout().Container, null,
                eventSource: EventSource, revision: Revision, isReady: false)
            : new ContainerSnapshot(Container.Id, Container.Kind, Container.Icon, Container.Items, Container,
                EventSource, Revision, rejectContainers: Container.RejectContainers, isReady: Ready, reserved: Body.CaptureReservations());

        public void Commit(object prepared)
        {
            Container.Commit((BackpackContainerData.PreparedContents)prepared);
            Revision++;
        }
    }
}
