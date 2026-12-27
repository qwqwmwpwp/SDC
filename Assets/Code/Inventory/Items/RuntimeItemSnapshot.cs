using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;

namespace RPG4.Backpack.Items
{
    /// <summary>单个可随机化数值节点的运行时状态：节点由「顶层片段下标 + 嵌套 Modifier 下标」寻址，只有 LabeledNumberFragment 及其派生类型在运行时携带随机化结果，其余片段字段来自模板、不进入运行时快照。</summary>
    public readonly struct FragmentNumberState : IEquatable<FragmentNumberState>
    {
        public const int SelfModifierIndex = -1; // 表示数值节点就是顶层片段自身的 Modifier 下标。

        private const int MaxIndex = ushort.MaxValue; // 顶层片段下标。

        /// <summary>以节点坐标与运行时数值构造状态；下标越界或数值为 NaN / 无穷大时抛出异常。</summary>
        public FragmentNumberState(int fragmentIndex, int modifierIndex, float value)
        {
            if (fragmentIndex < 0 || fragmentIndex > MaxIndex)
            {
                throw new ArgumentOutOfRangeException(nameof(fragmentIndex), fragmentIndex, $"片段下标必须在 0..{MaxIndex} 范围内。");
            }

            if (modifierIndex < SelfModifierIndex || modifierIndex >= RuntimeItemSnapshot.MaxNumberStateCount)
            {
                throw new ArgumentOutOfRangeException(nameof(modifierIndex), modifierIndex, $"Modifier 下标必须在 {SelfModifierIndex}..{RuntimeItemSnapshot.MaxNumberStateCount - 1} 范围内。");
            }

            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "运行时数值必须是有限数。");
            }

            FragmentIndex = fragmentIndex;
            ModifierIndex = modifierIndex;
            Value = value;
        }

        public int FragmentIndex { get; } // 顶层片段下标（对应 RuntimeItem.Fragments 的下标）。

        public int ModifierIndex { get; } // 嵌套 Modifier 下标；SelfModifierIndex 表示片段自身。

        public float Value { get; } // 运行时数值（服务端随机化结果，客户端原样恢复、不重新随机）。

        /// <inheritdoc/>
        public bool Equals(FragmentNumberState other)
        {
            return FragmentIndex == other.FragmentIndex
                && ModifierIndex == other.ModifierIndex
                && Value.Equals(other.Value);
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            return obj is FragmentNumberState other && Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = FragmentIndex;
                hash = (hash * 397) ^ ModifierIndex;
                hash = (hash * 397) ^ Value.GetHashCode();
                return hash;
            }
        }

        /// <summary>可诊断文本，例如 [0] 或 [2.1]。</summary>
        public override string ToString()
        {
            return ModifierIndex == SelfModifierIndex
                ? "[" + FragmentIndex + "]"
                : "[" + FragmentIndex + "." + ModifierIndex + "]";
        }
    }

    public readonly struct InstalledItemSnapshot : IEquatable<InstalledItemSnapshot>
    {
        public string SlotId { get; }
        public RuntimeItemSnapshot Item { get; }
        public InstalledItemSnapshot(string slotId, RuntimeItemSnapshot item)
        {
            if (!ItemAssemblySlots.IsValid(slotId)) throw new ArgumentException("装配槽标识无效。", nameof(slotId));
            SlotId = slotId; Item = item;
        }
        public bool Equals(InstalledItemSnapshot other) => string.Equals(SlotId, other.SlotId, StringComparison.Ordinal) && Item.Equals(other.Item);
        public override bool Equals(object obj) => obj is InstalledItemSnapshot other && Equals(other);
        public override int GetHashCode() => (SlotId == null ? 0 : StringComparer.Ordinal.GetHashCode(SlotId)) * 397 ^ Item.GetHashCode();
    }

    /// <summary>运行时物品的完整运行时快照：身份 + 类型 + 堆叠数 + 全部可随机化数值节点的当前值；不含 Unity Object 引用与网格位置（位置由本地表现层负责），与网络框架解耦、编码由 RuntimeItemSnapshotCodec 显式完成。</summary>
    public readonly struct RuntimeItemSnapshot : IEquatable<RuntimeItemSnapshot>
    {
        public const int MaxDepth = 4;
        public const int MaxTreeItems = 32;

        public const int MaxNumberStateCount = 64; // 单个物品允许携带的数值节点上限（防御异常载荷导致的分配放大）。

        public const int MaxItemTypeLength = 128; // 物品类型标签串的最大长度。

        private readonly IReadOnlyList<InstalledItemSnapshot> installedChildren;
        private readonly FragmentNumberState[] numbers; // 数值状态数组。

        /// <summary>构造快照；数值节点数组为空、数量超限或堆叠数小于 1 时抛出异常。</summary>
        public RuntimeItemSnapshot(ItemId itemId, BackpackTag itemType, int stackCount, FragmentNumberState[] numbers,
            WeaponStateSnapshot weapon, MagazineStateSnapshot magazine, IEnumerable<InstalledItemSnapshot> installedChildren)
        {
            if (numbers == null) throw new ArgumentNullException(nameof(numbers));
            if (numbers.Length > MaxNumberStateCount)
            {
                throw new ArgumentException($"数值节点数量 {numbers.Length} 超过上限 {MaxNumberStateCount}。", nameof(numbers));
            }

            if (stackCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(stackCount), stackCount, "堆叠数必须大于 0。");
            }

            this.numbers = (FragmentNumberState[])numbers.Clone();
            ItemId = itemId;
            ItemType = itemType;
            StackCount = stackCount;
            Weapon = weapon;
            Magazine = magazine;
            var children = new List<InstalledItemSnapshot>();
            var slots = new HashSet<string>(StringComparer.Ordinal);
            if (installedChildren == null) throw new ArgumentNullException(nameof(installedChildren));
            foreach (InstalledItemSnapshot child in installedChildren)
            {
                if (!ItemAssemblySlots.IsValid(child.SlotId) || !slots.Add(child.SlotId) || children.Count >= MaxTreeItems - 1)
                    throw new ArgumentException("装配槽标识无效、重复或子节点超限。", nameof(installedChildren));
                children.Add(child);
            }
            children.Sort((left, right) => StringComparer.Ordinal.Compare(left.SlotId, right.SlotId));
            this.installedChildren = children.AsReadOnly();
        }

        public ItemId ItemId { get; }

        public BackpackTag ItemType { get; } // 物品类型标签（模板身份）。

        public int StackCount { get; } // 快照时刻的堆叠数副本；唯一来源仍是 RuntimeItem.StackCount。
        public WeaponStateSnapshot Weapon { get; }
        public MagazineStateSnapshot Magazine { get; }
        public IReadOnlyList<InstalledItemSnapshot> InstalledChildren => installedChildren ?? Array.Empty<InstalledItemSnapshot>();

        public IReadOnlyList<FragmentNumberState> Numbers => numbers ?? Array.Empty<FragmentNumberState>(); // 按节点坐标升序排列的数值状态，顺序与模板遍历顺序一致，供确定性比较与载荷编码使用。

        /// <inheritdoc/>
        public bool Equals(RuntimeItemSnapshot other)
        {
            if (ItemId != other.ItemId || StackCount != other.StackCount) return false;
            if (ItemType != other.ItemType) return false;
            if (!Equals(Weapon, other.Weapon) || !Equals(Magazine, other.Magazine)) return false;

            if (InstalledChildren.Count != other.InstalledChildren.Count) return false;
            for (int i = 0; i < InstalledChildren.Count; i++) if (!InstalledChildren[i].Equals(other.InstalledChildren[i])) return false;
            IReadOnlyList<FragmentNumberState> left = Numbers;
            IReadOnlyList<FragmentNumberState> right = other.Numbers;
            if (left.Count != right.Count) return false;

            for (int i = 0; i < left.Count; i++)
            {
                if (!left[i].Equals(right[i])) return false;
            }

            return true;
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            return obj is RuntimeItemSnapshot other && Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = ItemId.GetHashCode();
                hash = (hash * 397) ^ StackCount;
                hash = (hash * 397) ^ ItemType.GetHashCode();
                hash = (hash * 397) ^ (Weapon?.GetHashCode() ?? 0);
                hash = (hash * 397) ^ (Magazine?.GetHashCode() ?? 0);
                foreach (InstalledItemSnapshot child in InstalledChildren) hash = hash * 397 ^ child.GetHashCode();
                IReadOnlyList<FragmentNumberState> list = Numbers;
                for (int i = 0; i < list.Count; i++)
                {
                    hash = (hash * 397) ^ list[i].GetHashCode();
                }

                return hash;
            }
        }

        /// <summary>可诊断文本，例如 ItemId(7) IronOre x3 nodes=2。</summary>
        public override string ToString()
        {
            return ItemId + " " + ItemType + " x" + StackCount + " nodes=" + Numbers.Count;
        }
    }

    // 逐发保留弹种和顺序，配置与解码共用可保存的弹数上限。
    public sealed class MagazineStateSnapshot : IEquatable<MagazineStateSnapshot>
    {
        internal const int MaxRounds = 256;
        public IReadOnlyList<BackpackTag> Rounds { get; }
        public MagazineStateSnapshot(IEnumerable<BackpackTag> rounds)
        {
            if (rounds == null) throw new ArgumentNullException(nameof(rounds));
            var copy = new List<BackpackTag>();
            foreach (BackpackTag round in rounds)
            {
                if (copy.Count >= MaxRounds) throw new ArgumentException($"弹匣状态超过{MaxRounds}发。");
                WeaponDefinitionValidation.Tag(round, false, nameof(rounds));
                copy.Add(round);
            }
            Rounds = copy.AsReadOnly();
        }
        public bool Equals(MagazineStateSnapshot other)
        {
            if (other == null || Rounds.Count != other.Rounds.Count) return false;
            for (int i = 0; i < Rounds.Count; i++) if (!Rounds[i].Equals(other.Rounds[i])) return false;
            return true;
        }
        public override bool Equals(object obj) => Equals(obj as MagazineStateSnapshot);
        public override int GetHashCode()
        {
            int hash = 17;
            unchecked { foreach (BackpackTag round in Rounds) hash = hash * 31 + round.GetHashCode(); }
            return hash;
        }
    }

    // 枪身的持久状态，弹匣与其他配件由装配树分别保存。
    public sealed class WeaponStateSnapshot : IEquatable<WeaponStateSnapshot>
    {
        public float Durability { get; }
        public BackpackTag ChamberAmmo { get; }
        public ulong ShotSequence { get; }
        public WeaponStateSnapshot(float durability, BackpackTag chamberAmmo, ulong shotSequence)
        {
            WeaponDefinitionValidation.Number(durability, 0f, nameof(durability));
            WeaponDefinitionValidation.Tag(chamberAmmo, true, nameof(chamberAmmo));
            Durability = durability; ChamberAmmo = chamberAmmo; ShotSequence = shotSequence;
        }

        // 弹匣与配件由物品树统一比较。
        public bool Equals(WeaponStateSnapshot other) => other != null && Durability.Equals(other.Durability)
            && ChamberAmmo == other.ChamberAmmo && ShotSequence == other.ShotSequence;
        public override bool Equals(object obj) => Equals(obj as WeaponStateSnapshot);
        public override int GetHashCode() => (Durability, ChamberAmmo, ShotSequence).GetHashCode();
    }
}
