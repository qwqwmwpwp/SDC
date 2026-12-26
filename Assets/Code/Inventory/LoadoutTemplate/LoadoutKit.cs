using System;
using System.Collections.Generic;
using System.IO;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 一次性准备好的十槽装备。只在角色首次建库时接管它，重连不会再次发放。
    public sealed partial class LoadoutKit
    {
        public const int PageCount = 2;
        private const int Rows = 14;
        private const int Version = 1;
        private const byte ArchiveWithReturns = 2;
        private const int MaxKitBytes = 32768;
        private enum Source { Archive, Deployment, Settlement }
        internal readonly Dictionary<LoadoutSlotId, ItemDisplayData> Items = new();
        internal LoadoutSlotId Selection;
        public LootSource[] Warehouse { get; private set; }
        private readonly List<ItemDisplayData> pending = new();
        public IReadOnlyList<ItemDisplayData> Pending => pending;
        private Dictionary<string, string> origins;
        public IReadOnlyDictionary<string, string> OriginalIds => origins;
        private LoadoutKit() { }

        public static LootSource CreatePage(IEnumerable<ItemDisplayData> items) =>
            LootSource.CreateWarehouse(items, Rows);

        // 只在本机存档时附加仓库。装备上行没有仓库、容器形状、物品图标或战斗属性字段。
        public static byte[] Capture(RoleLoadoutController role, LootSource[] warehouse = null,
            IReadOnlyList<ItemDisplayData> returns = null) =>
            Encode(role, warehouse, false, null, returns);

        // 按最终状态打包，死亡与超时都只保留保险箱。非交易物品的空口袋在领取时创建。
        public static byte[] CaptureResult(RoleLoadoutController role, bool safeOnly, Action<string> carried) =>
            Encode(role, null, safeOnly, carried);

        private static byte[] Encode(RoleLoadoutController role, LootSource[] warehouse, bool safeOnly,
            Action<string> carried, IReadOnlyList<ItemDisplayData> returns = null)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            // 仅含待领物品的本地档案扩展尾部。空列表、出战及结算保持原编码。
            bool includeReturns = warehouse != null && returns is { Count: > 0 };
            writer.Write(includeReturns ? ArchiveWithReturns : (byte)Version);
            writer.Write((byte)role.SelectedWeaponSlot);
            foreach (var slot in LoadoutSlots.All)
            {
                var entry = safeOnly && slot != LoadoutSlotId.SafeBox ? null : role.GetRoleSlot(slot).Item;
                WriteItem(writer, entry, carried);
            }
            if (stream.Length > MaxKitBytes) throw new InvalidDataException("随身装备数据过大。");
            if (warehouse != null)
                foreach (var page in warehouse) WriteGrid(writer, page.GroundItems);
            if (includeReturns)
            {
                writer.Write(returns.Count);
                foreach (var item in returns) WriteItem(writer, item, null);
            }
            return stream.ToArray();
        }

        private static void WriteGrid(BinaryWriter writer, IReadOnlyList<ItemDisplayData> items, Action<string> carried = null)
        {
            writer.Write(checked((byte)items.Count));
            foreach (var item in items) WriteItem(writer, item, carried);
        }

        private static void WriteItem(BinaryWriter writer, ItemDisplayData entry, Action<string> carried)
        {
            writer.Write(entry != null);
            if (entry == null) return;
            var item = LoadoutItemValue.Capture(entry, false);
            writer.Write(item.Definition);
            writer.Write(item.Id);
            writer.Write(checked((byte)item.Origin.x));
            writer.Write(checked((byte)item.Origin.y));
            writer.Write(item.Rotated);
            writer.Write(item.Count);
            writer.Write(item.RuntimeId);
            writer.Write(checked((ushort)(item.Payload?.Length ?? 0)));
            if (item.Payload != null) writer.Write(item.Payload);
            if (entry.Storage != null) WriteGrid(writer, entry.Storage.Items, carried);
            if (carried == null) return;
            carried(entry.Id);
            // 换过弹匣后，整枪和原弹匣可能分别由不同玩家带出。
            foreach (var child in ItemAssemblyTraversal.Enumerate(entry.RuntimeItem, false))
                carried(RuntimeKey(child.ItemId));
        }

        private static string RuntimeKey(ItemId id) =>
            "runtime/" + id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public static bool TryPrepare(RoleLoadoutController template, byte[] bytes, out LoadoutKit kit, out string error)
        {
            kit = null;
            try
            {
                if (bytes == null || bytes.Length > MaxKitBytes) throw new InvalidDataException("出战装备长度无效。");
                kit = Read(template, bytes, Source.Deployment);
                error = null;
                return true;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or
                                      InvalidOperationException or OverflowException or FormatException)
            {
                error = "出战装备未通过校验。请检查物品和游戏版本。";
                return false;
            }
        }

        public static LoadoutKit RestoreArchive(RoleLoadoutController template, byte[] data) =>
            Read(template, data, Source.Archive);

        // 结算装备需要与本地仓库中的运行编号共存，重新发号时不重掷属性。
        public static LoadoutKit RestoreResult(RoleLoadoutController template, byte[] data)
        {
            if (data == null || data.Length > MaxKitBytes) throw new InvalidDataException("结算装备长度无效。");
            var kit = Read(template, data, Source.Settlement);
            kit.EnsurePocket(template);
            return kit;
        }

        private static LoadoutKit Read(RoleLoadoutController template, byte[] bytes, Source source)
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, false));
            byte version = reader.ReadByte();
            if (version != Version && !(source == Source.Archive && version == ArchiveWithReturns))
                throw new InvalidDataException("整备版本不一致。");
            var kit = new LoadoutKit { Selection = (LoadoutSlotId)reader.ReadByte() };
            if (!kit.Selection.Layout().IsWeapon) throw new InvalidDataException("武器选择无效。");
            if (source == Source.Deployment) kit.origins = new Dictionary<string, string>(StringComparer.Ordinal);
            var decoder = new Decoder(template, reader, source, kit.origins);
            foreach (var slot in LoadoutSlots.All)
            {
                var item = decoder.Item(true);
                var config = template.RequireSlot(slot);
                if (item != null)
                {
                    if (item.Origin != Vector2Int.zero || item.ContainerType != slot.Layout().Container)
                        throw new InvalidDataException("装备位置不合法。");
                    if (!config.rule.Accepts(item, out string reason)) throw new InvalidDataException(reason);
                }
                kit.Items.Add(slot, item);
            }
            if (source == Source.Archive)
            {
                kit.Warehouse = new LootSource[PageCount];
                for (int i = 0; i < PageCount; i++)
                    kit.Warehouse[i] = CreatePage(decoder.Grid(BackpackContainerData.MaxColumns * Rows, true));
                // 与随身、仓库共用一次解码，防止待领物和现有装备复用同一实例号。
                if (version == ArchiveWithReturns)
                {
                    int count = reader.ReadInt32();
                    if (count <= 0 || count > bytes.Length - reader.BaseStream.Position)
                        throw new InvalidDataException("待领物品数量无效。");
                    for (int i = 0; i < count; i++)
                        kit.pending.Add(decoder.Item(false) ?? throw new InvalidDataException("待领物品为空。"));
                }
            }
            if (reader.BaseStream.Position != bytes.Length) throw new InvalidDataException("整备内容存在多余数据。");
            decoder.Complete();
            return kit;
        }

        // 本机读档保留物品身份。房主只接受本地清单中的定义，重建容器形状，
        // 给每棵装配树重新发号，防止两台电脑用相同的编号指向不同物品。
        private sealed class Decoder
        {
            private readonly RoleLoadoutController role;
            private readonly BinaryReader reader;
            private readonly Source source;
            private readonly Dictionary<string, string> origins;
            private readonly Func<ItemId, ItemId> reissue;
            private readonly HashSet<ulong> runtimeIds = new();
            private readonly HashSet<string> bodies = new();

            internal Decoder(RoleLoadoutController role, BinaryReader reader, Source source,
                Dictionary<string, string> origins)
            {
                this.role = role;
                this.reader = reader;
                this.source = source;
                this.origins = origins;
                if (source != Source.Archive) reissue = Issue;
            }

            // 发号时取得新旧对应关系，不依赖装配树遍历顺序或物品所在格。
            private ItemId Issue(ItemId original)
            {
                var next = LoadoutRuntimeItems.SharedItemIds.Next();
                origins?.Add(RuntimeKey(next), RuntimeKey(original));
                return next;
            }

            // 整批解码成功后再推进本机发号器。客户端上报的编号不影响房主的发号范围。
            internal void Complete()
            {
                if (runtimeIds.Contains(ulong.MaxValue)) throw new InvalidDataException("物品编号超出允许范围。");
                if (source != Source.Archive) return;
                ulong highest = 0;
                foreach (ulong id in runtimeIds) highest = Math.Max(highest, id);
                LoadoutRuntimeItems.SharedItemIds.Observe(new ItemId(highest));
            }

            internal List<ItemDisplayData> Grid(int capacity, bool allowBags)
            {
                int count = reader.ReadByte();
                if (count > capacity) throw new InvalidDataException("储物区已满。");
                var items = new List<ItemDisplayData>(count);
                for (int i = 0; i < count; ++i)
                    items.Add(Item(allowBags) ?? throw new InvalidDataException("格子物品为空。"));
                return items;
            }

            internal ItemDisplayData Item(bool allowBags)
            {
                if (!reader.ReadBoolean()) return null;
                var item = new LoadoutItemValue
                {
                    Definition = reader.ReadString(),
                    Id = reader.ReadString(),
                    Origin = new Vector2Int(reader.ReadByte(), reader.ReadByte()),
                    Rotated = reader.ReadBoolean(),
                    Count = reader.ReadInt32(),
                    RuntimeId = reader.ReadUInt64()
                };
                int length = reader.ReadUInt16();
                if (item.Id.Length == 0 || item.Id.Length > 150 || item.Count < 1 ||
                    length > reader.BaseStream.Length - reader.BaseStream.Position)
                    throw new InvalidDataException("物品记录无效。");
                var definition = role.ResolveDefinition(item.Definition);
                BackpackContainerData storage = null;
                if (definition.ContainerType != ContainerKind.None)
                {
                    if (!allowBags || item.RuntimeId != 0 || item.Count != 1 || length != 0 || !bodies.Add(item.Id))
                        throw new InvalidDataException("容器身份或嵌套关系无效。");
                    if (source != Source.Archive)
                    {
                        string id = "bag@" + Guid.NewGuid().ToString("N");
                        origins?.Add(id, item.Id);
                        item.Id = id;
                    }
                    var controller = Container(definition);
                    if (!controller.TryBuildShape(out var shape, out string error) ||
                        !BackpackContainerData.TryCreate(item.Id + "/grid", definition.ContainerType, definition.Icon, shape,
                            Grid(shape.Count, false), out storage, out error)) throw new InvalidDataException(error);
                }
                else
                {
                    if (item.RuntimeId == 0) throw new InvalidDataException("出战物品身份无效。");
                    item.Payload = reader.ReadBytes(length);
                }
                return item.Restore(definition, role.ManifestCatalog, storage, runtimeIds, reissue,
                    source == Source.Settlement);
            }

            private BackpackContainerController Container(LoadoutItemDefinition definition)
            {
                foreach (var config in role.Configuration)
                    if (config.containerController && config.containerController.BodyDefinition == definition)
                        return config.containerController;
                throw new InvalidDataException("未知容器。");
            }
        }
    }
}
