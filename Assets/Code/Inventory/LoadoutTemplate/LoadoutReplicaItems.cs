using System.Collections.Generic;
using System.IO;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 传输值不包含 Unity 对象。物品定义决定外观，运行实例号和装配树决定实际身份。
    public struct LoadoutItemValue
    {
        public string Definition, Id;
        public Vector2Int Origin;
        public int Count;
        public bool Rotated;
        public ulong RuntimeId;
        public byte[] Payload;

        internal static LoadoutItemValue Capture(InventoryEntry item, bool visibleOnly)
        {
            if (item == null) return default;
            var result = new LoadoutItemValue
            {
                Definition = item.DefinitionId, Id = item.Id, Origin = item.Origin, Count = item.Count,
                Rotated = item.Rotated, RuntimeId = item.RuntimeItemId
            };
            if (item.RuntimeItem == null) return result;
            if (!RuntimeItemSnapshotCodec.TryCapture(item.RuntimeItem, visibleOnly, out var snapshot, out string error) ||
                !RuntimeItemSnapshotCodec.TryEncodeSnapshot(snapshot, out result.Payload, out error))
                throw new InvalidDataException(error);
            return result;
        }

        // 出战和结算在接收端重新发号，普通存档与同步保留原编号。
        internal InventoryEntry Restore(LoadoutItemDefinition definition, ItemManifestCatalog catalog,
            BackpackContainerData storage = null, HashSet<ulong> kitIds = null,
            System.Func<ItemId, ItemId> reissue = null, bool preserveValues = false)
        {
            RuntimeItem runtime = null;
            if (RuntimeId != 0)
            {
                if (!definition.Manifest || Id != LoadoutRuntimeItems.Key(new ItemId(RuntimeId)))
                    throw new InvalidDataException("物品清单或运行身份不一致。");
                if (!RuntimeItemSnapshotCodec.TryDecodeSnapshot(new ItemId(RuntimeId), definition.Manifest.ItemType,
                    Count, Payload, out var snapshot, out string error)) throw new InvalidDataException(error);
                if (kitIds != null && snapshot.Version != RuntimeItemSnapshot.CurrentVersion)
                    throw new InvalidDataException("出战物品版本不匹配。");
                if (!definition.Manifest.TryRestoreRuntimeItem(snapshot, catalog, kitIds, reissue, out runtime, out error,
                    preserveValues))
                    throw new InvalidDataException(error);
            }
            var entry = definition.Create(Id, Origin, Count, storage, runtime, createRuntime: false);
            return Rotated ? entry.WithRotation(true) : entry;
        }
    }

    // 角色槽和地面格共享同一种条目。普通储物格禁止嵌套容器，因此只需一层内容。
    public struct LoadoutEntryValue
    {
        public LoadoutItemValue Item;
        public string StorageId;
        public int StorageRevision;
        public Vector2Int[] Cells;
        public LoadoutItemValue[] Contents;

        internal static LoadoutEntryValue Capture(InventoryEntry item, bool visibleOnly = false,
            BackpackContainerData grid = null)
        {
            var result = new LoadoutEntryValue { Item = LoadoutItemValue.Capture(item, visibleOnly) };
            var storage = grid ?? item?.Storage;
            if (visibleOnly || storage == null) return result;
            result.StorageId = storage.Id;
            result.StorageRevision = storage.Revision;
            result.Cells = new Vector2Int[storage.ValidCells.Count];
            for (int i = 0; i < result.Cells.Length; i++) result.Cells[i] = storage.ValidCells[i];
            result.Contents = new LoadoutItemValue[storage.Items.Count];
            for (int i = 0; i < result.Contents.Length; i++)
                result.Contents[i] = LoadoutItemValue.Capture(storage.Items[i], false);
            return result;
        }

        // 观察者只收到容器本体。没有储物编号时不读取格形或内容，也不创建新储物实例。
        internal InventoryEntry Restore(LoadoutCatalog catalog)
        {
            if (string.IsNullOrEmpty(Item.Id)) return null;
            var definition = catalog.ResolveDefinition(Item.Definition);
            var storage = string.IsNullOrEmpty(StorageId) ? null :
                RestoreStorage(catalog, definition.ContainerType, definition.Icon);
            return Item.Restore(definition, catalog.ManifestCatalog, storage);
        }

        // 地面散物区和只掉落内容的口袋可以只有内格，不要求同时存在本体。
        internal BackpackContainerData RestoreStorage(LoadoutCatalog catalog, ContainerKind kind, Sprite icon)
        {
            var items = new List<InventoryEntry>(Contents.Length);
            foreach (var item in Contents)
                items.Add(item.Restore(catalog.ResolveDefinition(item.Definition), catalog.ManifestCatalog));
            if (!BackpackContainerData.TryCreate(StorageId, kind, icon, Cells, items,
                out var storage, out string error)) throw new InvalidDataException(error);
            storage.RestoreRevision(StorageRevision);
            return storage;
        }
    }

    // 无本体的口袋及散物也有自己的格子、内容和版本。每个分区的物品只编码一次。
    public struct LootSectionValue
    {
        public LootSectionKind Kind;
        public ContainerKind Container;
        public LoadoutEntryValue Entry;
    }

    public struct GroundLootValue
    {
        public string Id;
        public int Revision;
        public bool WithdrawalOnly;
        public LootSectionValue[] Sections;

        public static GroundLootValue Capture(LootSource source)
        {
            var sections = new LootSectionValue[source.Sections.Count];
            for (int i = 0; i < sections.Length; i++)
            {
                var part = source.Sections[i];
                var grid = part.GridEndpoint.Data;
                sections[i] = new LootSectionValue
                {
                    Kind = part.Kind, Container = grid.Kind,
                    Entry = LoadoutEntryValue.Capture(part.BodyEndpoint?.Body, grid: grid)
                };
            }
            return new GroundLootValue
            {
                Id = source.Id, Revision = source.Revision, Sections = sections,
                WithdrawalOnly = source.AccessPolicy == LootAccessPolicy.WithdrawalOnly
            };
        }

        public LootSource Restore(LoadoutCatalog catalog)
        {
            var source = LootSource.CreateReplica(Id, Revision, WithdrawalOnly);
            foreach (var section in Sections)
            {
                var body = section.Entry.Restore(catalog);
                var grid = body?.Storage ?? section.Entry.RestoreStorage(catalog, section.Container, null);
                source.Add(section.Kind, grid, body);
            }
            source.Activate();
            return source;
        }
    }
}
