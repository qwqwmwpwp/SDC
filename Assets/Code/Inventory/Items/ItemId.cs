using System;

namespace RPG4.Backpack.Items
{
    /// <summary>运行时物品实例的唯一不可变标识：0（None）表示无标识，有效标识由 ItemIdGenerator 产出且不小于 1，与模板类型身份无关；本类型不感知网络框架，跨端传输由适配层显式读写底层 Value。</summary>
    public readonly struct ItemId : IEquatable<ItemId>, IComparable<ItemId>
    {
        public const ulong NoneValue = 0UL; // 「无标识」的底层值，恒为 0。

        public static readonly ItemId None = default; // 无标识值，等价于 default(ItemId)。

        private readonly ulong value; // 底层标识值。

        /// <summary>以指定底层值构造标识；传 0 得到 None。</summary>
        public ItemId(ulong value)
        {
            this.value = value;
        }

        public ulong Value => value; // 底层标识值。

        public bool IsNone => value == NoneValue; // 是否为空标识。

        public bool IsValid => value != NoneValue; // 是否为有效标识（非 0）。

        /// <inheritdoc/>
        public bool Equals(ItemId other)
        {
            return value == other.value;
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            return obj is ItemId other && Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return value.GetHashCode();
        }

        /// <inheritdoc/>
        public int CompareTo(ItemId other)
        {
            return value.CompareTo(other.value);
        }

        /// <summary>可诊断文本，例如 ItemId(None) 或 ItemId(42)。</summary>
        public override string ToString()
        {
            return IsNone ? "ItemId(None)" : "ItemId(" + value + ")";
        }

        /// <summary>值相等。</summary>
        public static bool operator ==(ItemId left, ItemId right)
        {
            return left.value == right.value;
        }

        /// <summary>值不等。</summary>
        public static bool operator !=(ItemId left, ItemId right)
        {
            return left.value != right.value;
        }

        /// <summary>按底层值比较。</summary>
        public static bool operator <(ItemId left, ItemId right)
        {
            return left.value < right.value;
        }

        /// <summary>按底层值比较。</summary>
        public static bool operator <=(ItemId left, ItemId right)
        {
            return left.value <= right.value;
        }

        /// <summary>按底层值比较。</summary>
        public static bool operator >(ItemId left, ItemId right)
        {
            return left.value > right.value;
        }

        /// <summary>按底层值比较。</summary>
        public static bool operator >=(ItemId left, ItemId right)
        {
            return left.value >= right.value;
        }

        /// <summary>显式取出底层值（网络写入、存档等需要显式转换）。</summary>
        public static explicit operator ulong(ItemId id)
        {
            return id.value;
        }

        /// <summary>显式从底层值构造。</summary>
        public static explicit operator ItemId(ulong value)
        {
            return new ItemId(value);
        }
    }

    /// <summary>运行时物品标识生成器：在单个服务端会话内单调递增地产出 ItemId；只在服务端主线程使用、一个会话一个实例且不加锁，每次生成 O(1) 且无堆分配，标识空间耗尽时抛 OverflowException 绝不回绕。</summary>
    public sealed class ItemIdGenerator
    {
        public const ulong FirstValue = 1UL; // 首个有效标识的底层值。

        private ulong lastIssued; // 最近一次发放的底层值。
        private ulong lastAllowed = ulong.MaxValue;

        /// <summary>Install a durably reserved range before server world creation. Exhaustion always fails closed.</summary>
        public void ConfigurePersistentRange(ulong first, ulong last)
        {
            if (first == 0 || first > last || first <= lastIssued)
                throw new ArgumentOutOfRangeException(nameof(first), "持久物品号段必须位于已发放标识之后。");
            lastIssued = first - 1;
            lastAllowed = last;
        }

        /// <summary>创建从 FirstValue 开始发放的生成器。</summary>
        public ItemIdGenerator()
        {
        }

        /// <summary>创建从指定值之后继续递增的生成器，用于会话续接或存档恢复（0 表示尚未发放）。</summary>
        public ItemIdGenerator(ulong lastIssuedValue)
        {
            lastIssued = lastIssuedValue;
        }

        public ItemId LastIssued => new ItemId(lastIssued); // 最近一次发放的标识；尚未发放时为 ItemId.None。

        /// <summary>恢复已验证的权威存档后接续高水位；越过预留号段上界时不改变发号器。</summary>
        public void Observe(ItemId itemId)
        {
            if (itemId.Value > lastAllowed) throw new ArgumentOutOfRangeException(nameof(itemId), "恢复物品标识超出预留号段。");
            if (itemId.Value > lastIssued) lastIssued = itemId.Value;
        }

        /// <summary>产出下一个唯一标识；标识空间（ulong）耗尽时抛出 OverflowException，绝不回绕。</summary>
        public ItemId Next()
        {
            if (lastIssued >= lastAllowed)
            {
                throw new OverflowException("ItemId 标识空间已耗尽（ulong.MaxValue），拒绝回绕以避免产生重复标识。");
            }

            lastIssued++;
            return new ItemId(lastIssued);
        }
    }
}
