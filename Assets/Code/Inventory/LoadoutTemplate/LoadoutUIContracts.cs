using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public enum ContainerLayoutMode { AuthoredCells = 0, Rectangle = 1, Coordinates = 2 }
    public enum ContainerKind { None = 0, ChestRig = 1, Pocket = 2, Backpack = 3, SafeBox = 4 }
    public enum CellFeedback { Normal = 0, Hovered = 1, Allowed = 2, Blocked = 3 }
    public enum LoadoutDragKind { Item = 0, Container = 1 }
    // 序列化编号同时用于预制体与已保存的十槽装备数据。
    public enum LoadoutSlotId
    {
        ChestRig = 0, Pocket = 1, Backpack = 2, SafeBox = 3, Helmet = 4, BodyArmor = 5,
        SecondaryWeapon = 6, MeleeWeapon = 7, PrimaryWeapon1 = 8, PrimaryWeapon2 = 9
    }

    /// <summary>库存条目，保存物品实例、位置及独立储物实例的关联。</summary>
    public sealed class ItemDisplayData
    {
        // 固定物品身份、显示定义及其可选手持外观。
        public ItemDisplayData(string id, Vector2Int origin, Vector2Int size, Sprite icon,
            int count = 1, string name = null, ContainerKind containerType = ContainerKind.None,
            BackpackTag itemType = default, BackpackTag equipmentType = default, BackpackContainerData storage = null,
            string definitionId = null, bool rotated = false, RuntimeItem runtimeItem = null, GameObject heldPrefab = null)
        {
            Id = runtimeItem == null ? id ?? string.Empty : "runtime/" + runtimeItem.ItemId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture); Origin = origin; OriginalSize = size; Rotated = rotated; Icon = icon; Count = count;
            HeldPrefab = heldPrefab;
            Name = name ?? string.Empty; ContainerType = containerType; RuntimeItem = runtimeItem;
            ItemType = itemType; EquipmentType = equipmentType; Storage = storage; DefinitionId = definitionId ?? string.Empty;
        }
        public string Id { get; }
        public string DefinitionId { get; }
        public GameObject HeldPrefab { get; }
        public Vector2Int Origin { get; }
        public Vector2Int OriginalSize { get; }
        public bool Rotated { get; }
        public Vector2Int Size => Rotated ? new Vector2Int(OriginalSize.y, OriginalSize.x) : OriginalSize;
        public Sprite Icon { get; }
        public int Count { get; }
        public RuntimeItem RuntimeItem { get; }
        public ulong RuntimeItemId => RuntimeItem?.ItemId.Value ?? 0UL;
        public string Name { get; }
        public ContainerKind ContainerType { get; }
        public BackpackTag ItemType { get; }
        public BackpackTag EquipmentType { get; }
        public BackpackContainerData Storage { get; }
        public bool IsContainer => ContainerType != ContainerKind.None || Storage != null;
        // 移动库存条目并保留显示定义选定的外观。
        public ItemDisplayData At(Vector2Int origin) => Place(origin, Rotated);
        public ItemDisplayData WithRotation(bool rotated) => Place(Origin, rotated);
        internal ItemDisplayData Place(Vector2Int origin, bool rotated) => origin == Origin && rotated == Rotated
            ? this : new ItemDisplayData(Id, origin, OriginalSize, Icon, Count, Name, ContainerType, ItemType,
                EquipmentType, Storage, DefinitionId, rotated, RuntimeItem, HeldPrefab);
        // 尺寸计算需要遍历装配树，同一条目一次取齐宽高。
        internal static Vector2Int RuntimeSize(RuntimeItem runtime)
        {
            var size = runtime.Size;
            return new Vector2Int(size.X, size.Y);
        }

        // 将条目绑定到事务副本并重新读取占格。
        internal ItemDisplayData WithRuntime(RuntimeItem runtime)
        {
            var size = runtime == null ? OriginalSize : RuntimeSize(runtime);
            int count = runtime?.StackCount ?? Count;
            if (runtime == RuntimeItem && count == Count && size == OriginalSize) return this;
            return new ItemDisplayData(Id, Origin, size, Icon, count, Name, ContainerType, ItemType,
                EquipmentType, Storage, DefinitionId, Rotated, runtime, HeldPrefab);
        }
    }

    /// <summary>只读端点快照。EventSource 仅用于定向事件路由。</summary>
    public sealed class ContainerSnapshot
    {
        public ContainerSnapshot(string id, ContainerKind kind, Sprite icon,
            IEnumerable<ItemDisplayData> items = null, IEnumerable<Vector2Int> validCells = null,
            object eventSource = null, int revision = 0, bool isSlot = false,
            LoadoutSlotRule rule = null, bool rejectContainers = true, bool isReady = true, bool withdrawalOnly = false)
        {
            Id = id ?? string.Empty; Kind = kind; Icon = icon; EventSource = eventSource;
            WithdrawalOnly = withdrawalOnly; Revision = revision; IsSlot = isSlot; Rule = rule; RejectContainers = rejectContainers; IsReady = isReady;
            Items = items == null ? Array.Empty<ItemDisplayData>() : new List<ItemDisplayData>(items).AsReadOnly();
            ValidCells = validCells == null ? null : new List<Vector2Int>(validCells).AsReadOnly();
        }
        public string Id { get; }
        public ContainerKind Kind { get; }
        public Sprite Icon { get; }
        public IReadOnlyList<ItemDisplayData> Items { get; }
        public IReadOnlyList<Vector2Int> ValidCells { get; }
        public object EventSource { get; }
        public int Revision { get; }
        public bool IsSlot { get; }
        public LoadoutSlotRule Rule { get; }
        public bool RejectContainers { get; }
        public bool IsReady { get; }
        public bool WithdrawalOnly { get; }
    }

    // 用于角色窗口与转移查找，读取端点实例和版本无需复制整份内容。
    internal interface IRoleDisplayEndpoint : ILoadoutEndpoint
    {
        (string id, int revision, int contents, bool ready) DisplayVersion { get; }
    }

    public interface ILoadoutEndpoint
    {
        object EventSource { get; }
        ContainerSnapshot Snapshot { get; }
        bool TryPrepare(IReadOnlyList<ItemDisplayData> items, out object prepared, out string error);
        void Commit(object prepared);
        void PublishChanged();
    }

    public readonly struct PlacementPreview
    {
        public PlacementPreview(bool allowed, string reason, Vector2Int origin, Vector2Int size)
        { Allowed = allowed; Reason = reason ?? string.Empty; Origin = origin; Size = size; }
        public bool Allowed { get; }
        public string Reason { get; }
        public Vector2Int Origin { get; }
        public Vector2Int Size { get; }
    }

    public readonly struct LoadoutDropIntent
    {
        public LoadoutDropIntent(LoadoutDragKind kind, string sourceContainerId, string targetContainerId,
            string itemId, Vector2Int origin, int sourceVersion, int targetVersion)
            : this(0, kind, sourceContainerId, targetContainerId, itemId, null,
                Vector2Int.zero, origin, Vector2Int.zero, sourceVersion, targetVersion) { }
        public LoadoutDropIntent(int requestId, LoadoutDragKind kind, string sourceContainerId,
            string targetContainerId, string itemId, string targetItemId, Vector2Int sourceOrigin,
            Vector2Int origin, Vector2Int targetItemOrigin, int sourceVersion, int targetVersion, bool? rotated = null)
        {
            RequestId = requestId; Kind = kind; SourceContainerId = sourceContainerId; TargetContainerId = targetContainerId;
            ItemId = itemId; TargetItemId = targetItemId; SourceOrigin = sourceOrigin; Origin = origin;
            Rotated = rotated; TargetItemOrigin = targetItemOrigin; SourceVersion = sourceVersion; TargetVersion = targetVersion;
        }
        public int RequestId { get; }
        public LoadoutDragKind Kind { get; }
        public string SourceContainerId { get; }
        public string TargetContainerId { get; }
        public string ItemId { get; }
        public string TargetItemId { get; }
        public Vector2Int SourceOrigin { get; }
        public Vector2Int Origin { get; }
        public Vector2Int TargetItemOrigin { get; }
        public int SourceVersion { get; }
        public int TargetVersion { get; }
        public bool? Rotated { get; }
        public bool IsSwap => !string.IsNullOrEmpty(TargetItemId);
    }
}
