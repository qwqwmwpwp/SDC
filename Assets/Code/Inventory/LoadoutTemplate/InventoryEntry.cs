using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 单件库存记录。定位与数量属于本次提交，图标、名称和模型由定义提供，内格跟随本体。
    public sealed class InventoryEntry
    {
        public string Id { get; }
        public LoadoutItemDefinition Definition { get; }
        public string DefinitionId => Definition.DefinitionId;
        public ContainerKind ContainerType => Definition.ContainerType;
        public Vector2Int Origin { get; }
        public Vector2Int OriginalSize { get; }
        public bool Rotated { get; }
        public Vector2Int Size => Rotated ? new Vector2Int(OriginalSize.y, OriginalSize.x) : OriginalSize;
        public int Count { get; }
        public RuntimeItem RuntimeItem { get; }
        public ulong RuntimeItemId => RuntimeItem?.ItemId.Value ?? 0UL;
        public BackpackContainerData Storage { get; }
        public bool IsContainer => ContainerType != ContainerKind.None || Storage != null;

        // 普通物品没有内格。容器本体须单件存放，内格类型一致且禁止嵌套。
        internal bool HasMatchingStorage => ContainerType == ContainerKind.None
            ? Storage == null
            : Count == 1 && Storage is { RejectContainers: true } bag && bag.Kind == ContainerType;

        internal InventoryEntry(LoadoutItemDefinition definition, string id, Vector2Int origin, Vector2Int size,
            int count, BackpackContainerData storage, RuntimeItem runtimeItem, bool rotated = false)
        {
            Definition = definition;
            Id = id;
            Origin = origin;
            OriginalSize = size;
            Rotated = rotated;
            Count = count;
            RuntimeItem = runtimeItem;
            Storage = storage;
        }

        internal InventoryEntry At(Vector2Int origin) => Place(origin, Rotated);
        internal InventoryEntry WithRotation(bool rotated) => Place(Origin, rotated);
        internal InventoryEntry Place(Vector2Int origin, bool rotated) => origin == Origin && rotated == Rotated
            ? this : new InventoryEntry(Definition, Id, origin, OriginalSize, Count, Storage, RuntimeItem, rotated);

        internal static Vector2Int RuntimeSize(RuntimeItem runtime)
        {
            var size = runtime.Size;
            return new Vector2Int(size.X, size.Y);
        }

        // 同一件物品换成改装或消耗后的工作副本，重新计算占格，保留具体外观定义。
        internal InventoryEntry WithRuntime(RuntimeItem runtime)
        {
            var size = runtime == null ? OriginalSize : RuntimeSize(runtime);
            int count = runtime?.StackCount ?? Count;
            if (runtime == RuntimeItem && count == Count && size == OriginalSize) return this;
            var id = runtime == null || runtime.ItemId == RuntimeItem?.ItemId ? Id : LoadoutRuntimeItems.Key(runtime.ItemId);
            return new InventoryEntry(Definition, id, Origin, size, count, Storage, runtime, Rotated);
        }
    }
}
