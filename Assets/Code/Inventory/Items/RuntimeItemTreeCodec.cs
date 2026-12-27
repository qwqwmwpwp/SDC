using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RPG4.Backpack.Core;

namespace RPG4.Backpack.Items
{
    // 整棵树共用一个版本，节点内直接读写数值和按父槽排列的子件。
    public static partial class RuntimeItemSnapshotCodec
    {
        private const byte FormatVersion = 4;
        private const int MaxPayloadBytes = ushort.MaxValue;
        private static readonly Encoding SlotEncoding = new UTF8Encoding(false, true);

        /// <summary>抓取包含运行状态和装配子物品的完整快照。</summary>
        public static bool TryCapture(RuntimeItem item, out RuntimeItemSnapshot snapshot, out string error) =>
            TryCapture(item, false, out snapshot, out error);

        // 公开外观保留装配关系，遍历时就略过耐久、膛弹、射击序号与弹匣内容。
        internal static bool TryCapture(RuntimeItem item, bool visibleOnly, out RuntimeItemSnapshot snapshot, out string error)
        {
            int count = 0;
            return TryCaptureTree(item, visibleOnly, 0, new HashSet<ulong>(), ref count, out snapshot, out error);
        }

        /// <summary>递归抓取物品节点并校验树深、节点数和身份唯一性。</summary>
        private static bool TryCaptureTree(RuntimeItem item, bool visibleOnly, int depth,
            HashSet<ulong> ids, ref int count, out RuntimeItemSnapshot snapshot, out string error)
        {
            snapshot = default;
            if (item == null || depth > RuntimeItemSnapshot.MaxDepth || ++count > RuntimeItemSnapshot.MaxTreeItems
                || !item.ItemId.IsValid || !ids.Add(item.ItemId.Value))
            { error = "物品树超限、包含循环或重复/无效子物品标识。"; return false; }
            if (!TryCaptureNumbers(item.Fragments, out var numbers, out error)) return false;
            WeaponStateSnapshot weapon = null;
            MagazineStateSnapshot magazine = item.MagazineState == null ? null :
                new MagazineStateSnapshot(visibleOnly ? Array.Empty<BackpackTag>() : item.MagazineState.Rounds);
            if (item.WeaponState != null)
            {
                WeaponItemState state = item.WeaponState;
                weapon = visibleOnly ? new WeaponStateSnapshot(0, default, 0) :
                    new WeaponStateSnapshot(state.Durability, state.ChamberAmmo, state.ShotSequence);
            }
            var children = new List<InstalledItemSnapshot>();
            foreach (var pair in item.Assembly.InstalledChildren)
            {
                if (!TryCaptureTree(pair.Value, visibleOnly, depth + 1, ids, ref count, out var child, out error)) return false;
                children.Add(new InstalledItemSnapshot(pair.Key, child));
            }
            snapshot = new RuntimeItemSnapshot(item.ItemId, item.ItemType, item.StackCount, numbers, weapon, magazine, children);
            return true;
        }

        public static bool TryEncodeSnapshot(RuntimeItemSnapshot snapshot, out byte[] payload, out string error)
        {
            payload = null;
            try
            {
                using (var stream = new MemoryStream())
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                {
                    writer.Write(FormatVersion);
                    int count = 0;
                    WriteItem(writer, snapshot, 0, new HashSet<ulong>(), ref count);
                    if (stream.Length > MaxPayloadBytes) throw new InvalidDataException("物品状态载荷超过上限。");
                    payload = stream.ToArray();
                }
                error = null; return true;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
            { error = exception.Message; return false; }
        }

        public static bool TryDecodeSnapshot(ItemId id, BackpackTag type, int stackCount, byte[] payload,
            out RuntimeItemSnapshot snapshot, out string error)
        {
            snapshot = default;
            if (payload == null || payload.Length == 0 || payload.Length > MaxPayloadBytes)
            { error = "物品状态载荷长度非法。"; return false; }
            try
            {
                using (var stream = new MemoryStream(payload, false))
                using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
                {
                    if (reader.ReadByte() != FormatVersion)
                        throw new InvalidDataException("物品快照版本不匹配。");
                    int count = 0;
                    var decoded = ReadItem(reader, 0, new HashSet<ulong>(), ref count);
                    if (stream.Position != stream.Length || decoded.ItemId != id || !decoded.ItemType.Equals(type) || decoded.StackCount != stackCount)
                        throw new InvalidDataException("载荷身份与条目不符，或有尾随字节。");
                    snapshot = decoded;
                }
                error = null; return true;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
            { error = exception.Message; return false; }
        }

        private static void CheckNode(ItemId id, int depth, HashSet<ulong> ids, ref int count)
        {
            if (depth > RuntimeItemSnapshot.MaxDepth || ++count > RuntimeItemSnapshot.MaxTreeItems
                || !id.IsValid || !ids.Add(id.Value))
                throw new InvalidDataException("物品树超限或有重复/无效子标识。");
        }

        private static void WriteTag(BinaryWriter writer, BackpackTag tag, bool optional = false)
        {
            // BackpackTag仅允许ASCII字母、数字、下划线和点，因此字符数与UTF8字节数一致。
            WeaponDefinitionValidation.Tag(tag, optional, "快照");
            byte[] bytes = Encoding.UTF8.GetBytes(tag.Name);
            writer.Write((ushort)bytes.Length); writer.Write(bytes);
        }

        private static BackpackTag ReadTag(BinaryReader reader, bool optional = false)
        {
            int length = reader.ReadUInt16();
            if (length > RuntimeItemSnapshot.MaxItemTypeLength || reader.BaseStream.Length - reader.BaseStream.Position < length)
                throw new InvalidDataException("快照标签长度非法。");
            var tag = new BackpackTag(Encoding.UTF8.GetString(reader.ReadBytes(length)));
            WeaponDefinitionValidation.Tag(tag, optional, "快照"); return tag;
        }

        private static void WriteItem(BinaryWriter writer, RuntimeItemSnapshot item, int depth, HashSet<ulong> ids, ref int count)
        {
            CheckNode(item.ItemId, depth, ids, ref count);
            writer.Write(item.ItemId.Value);
            WriteTag(writer, item.ItemType);
            writer.Write(item.StackCount);
            // 数值上限为 64。修饰器用有符号下标保留 -1（顶层片段）。
            writer.Write((byte)item.Numbers.Count);
            foreach (var number in item.Numbers)
            {
                writer.Write((ushort)number.FragmentIndex);
                writer.Write((sbyte)number.ModifierIndex);
                writer.Write(number.Value);
            }
            byte kind = item.Weapon != null ? (byte)1 : item.Magazine != null ? (byte)2 : (byte)0;
            if (item.Weapon != null && item.Magazine != null) throw new InvalidDataException("物品状态类型冲突。");
            writer.Write(kind);
            if (kind == 1)
            {
                WeaponStateSnapshot state = item.Weapon;
                writer.Write(state.Durability); WriteTag(writer, state.ChamberAmmo, true); writer.Write(state.ShotSequence);
            }
            else if (kind == 2)
            {
                writer.Write((ushort)item.Magazine.Rounds.Count);
                foreach (BackpackTag round in item.Magazine.Rounds) WriteTag(writer, round);
            }
            writer.Write((byte)item.InstalledChildren.Count);
            foreach (InstalledItemSnapshot child in item.InstalledChildren)
            { WriteSlotId(writer, child.SlotId); WriteItem(writer, child.Item, depth + 1, ids, ref count); }
        }

        private static void WriteSlotId(BinaryWriter writer, string slotId)
        {
            if (!ItemAssemblySlots.IsValid(slotId)) throw new InvalidDataException("槽标识无效。");
            byte[] bytes = SlotEncoding.GetBytes(slotId);
            writer.Write((ushort)bytes.Length); writer.Write(bytes);
        }

        private static string ReadSlotId(BinaryReader reader)
        {
            int length = reader.ReadUInt16();
            if (length > ItemAssemblySlots.MaxSlotIdLength * 4 || length > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("槽标识长度无效。");
            string slotId = SlotEncoding.GetString(reader.ReadBytes(length));
            if (!ItemAssemblySlots.IsValid(slotId)) throw new InvalidDataException("槽标识无效。");
            return slotId;
        }

        // 先限制树规模和节点条数，再按固定顺序读取。数值构造时核查下标与有限性。
        private static RuntimeItemSnapshot ReadItem(BinaryReader reader, int depth, HashSet<ulong> ids, ref int count)
        {
            var id = new ItemId(reader.ReadUInt64());
            CheckNode(id, depth, ids, ref count);
            BackpackTag type = ReadTag(reader);
            int stack = reader.ReadInt32();
            int numberCount = reader.ReadByte();
            if (stack < 1 || numberCount > RuntimeItemSnapshot.MaxNumberStateCount)
                throw new InvalidDataException("物品数量或数值节点数量非法。");
            var numbers = numberCount == 0 ? Array.Empty<FragmentNumberState>() : new FragmentNumberState[numberCount];
            for (int i = 0; i < numberCount; i++)
                numbers[i] = new FragmentNumberState(reader.ReadUInt16(), reader.ReadSByte(), reader.ReadSingle());
            byte kind = reader.ReadByte();
            WeaponStateSnapshot weapon = null; MagazineStateSnapshot magazine = null;
            if (kind == 1)
            {
                weapon = new WeaponStateSnapshot(reader.ReadSingle(), ReadTag(reader, true), reader.ReadUInt64());
            }
            else if (kind == 2)
            {
                int roundCount = reader.ReadUInt16();
                if (roundCount > MagazineStateSnapshot.MaxRounds) throw new InvalidDataException("弹数超限。");
                var rounds = new List<BackpackTag>();
                for (int i = 0; i < roundCount; i++) rounds.Add(ReadTag(reader));
                magazine = new MagazineStateSnapshot(rounds);
            }
            else if (kind != 0) throw new InvalidDataException("物品状态类型非法。");
            int childCount = reader.ReadByte();
            if (childCount > RuntimeItemSnapshot.MaxTreeItems - count)
                throw new InvalidDataException("子物品数量超限。");
            var children = new List<InstalledItemSnapshot>(childCount);
            for (int i = 0; i < childCount; i++)
            {
                string slotId = ReadSlotId(reader);
                children.Add(new InstalledItemSnapshot(slotId, ReadItem(reader, depth + 1, ids, ref count)));
            }
            return new RuntimeItemSnapshot(id, type, stack, numbers, weapon, magazine, children);
        }
    }
}
