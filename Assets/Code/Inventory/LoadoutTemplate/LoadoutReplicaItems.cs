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

        internal static LoadoutItemValue Capture(ItemDisplayData item, bool visibleOnly)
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
        internal ItemDisplayData Restore(LoadoutItemDefinition definition, ItemManifestCatalog catalog,
            BackpackContainerData storage = null, HashSet<ulong> kitIds = null,
            System.Func<ItemId, ItemId> reissue = null, bool preserveValues = false)
        {
            RuntimeItem runtime = null;
            if (RuntimeId != 0)
            {
                if (!definition.Manifest || Id != "runtime/" + RuntimeId)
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

        internal static LoadoutEntryValue Capture(ItemDisplayData item, bool visibleOnly = false,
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
    }

    public sealed partial class RoleLoadoutController
    {
        public LootSource RestoreGround(GroundLootValue value)
        {
            var source = LootSource.CreateReplica(value.Id, value.Revision, value.WithdrawalOnly);
            foreach (var section in value.Sections)
            {
                var body = RestoreEntry(section.Entry);
                var grid = body?.Storage ?? RestoreStorage(section.Entry, section.Container, null);
                source.Add(section.Kind, grid, body);
            }
            source.Activate();
            return source;
        }

        // 同一清单可以配多种手持模型。也要查初始装备和四个容器，不能只按运行类型查找。
        internal LoadoutItemDefinition ResolveDefinition(string id)
        {
            foreach (var slot in slots)
            {
                if (slot.initialItem && slot.initialItem.DefinitionId == id) return slot.initialItem;
                var controller = slot.containerController;
                if (!controller) continue;
                if (controller.BodyDefinition && controller.BodyDefinition.DefinitionId == id)
                    return controller.BodyDefinition;
                foreach (var content in controller.InitialContents)
                    if (content?.definition && content.definition.DefinitionId == id) return content.definition;
            }
            foreach (var definition in runtimeItemDefinitions)
                if (definition && definition.DefinitionId == id) return definition;
            throw new InvalidDataException("库存找不到物品显示定义 " + id);
        }

        private ItemDisplayData RestoreEntry(LoadoutEntryValue entry)
        {
            if (string.IsNullOrEmpty(entry.Item.Id)) return null;
            var definition = ResolveDefinition(entry.Item.Definition);
            var storage = string.IsNullOrEmpty(entry.StorageId) ? null :
                RestoreStorage(entry, definition.ContainerType, definition.Icon);
            return entry.Item.Restore(definition, manifestCatalog, storage);
        }

        private BackpackContainerData RestoreStorage(LoadoutEntryValue entry, ContainerKind kind, Sprite icon)
        {
            var items = new List<ItemDisplayData>(entry.Contents.Length);
            foreach (var item in entry.Contents)
                items.Add(item.Restore(ResolveDefinition(item.Definition), manifestCatalog));
            if (!BackpackContainerData.TryCreate(entry.StorageId, kind, icon,
                entry.Cells, items, out var storage, out string error)) throw new InvalidDataException(error);
            storage.RestoreRevision(entry.StorageRevision);
            return storage;
        }
    }
}
