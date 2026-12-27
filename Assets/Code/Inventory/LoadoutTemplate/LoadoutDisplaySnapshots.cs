using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>界面持有的物品值投影。实例关联在生成投影时转换为稳定编号。</summary>
    public sealed class ItemDisplaySnapshot
    {
        private readonly long sourceIdentity;

        private ItemDisplaySnapshot(InventoryEntry item)
        {
            sourceIdentity = LoadoutRuleSnapshot.IdentityOf(item);
            Id = item.Id;
            Origin = item.Origin;
            OriginalSize = item.OriginalSize;
            Rotated = item.Rotated;
            Icon = item.Definition.Icon;
            Count = item.Count;
            Name = item.Definition.DisplayName;
            // 只在构造界面快照时读运行时数据，弹匣内子弹与堆叠数量分别显示。
            var weapon = item.RuntimeItem?.WeaponState;
            var magazine = weapon?.Magazine?.MagazineState ?? item.RuntimeItem?.MagazineState;
            IsGun = weapon != null;
            Chambered = weapon != null && !weapon.ChamberAmmo.IsEmpty;
            Capacity = magazine?.Capacity ?? 0;
            Rounds = magazine?.RoundCount ?? 0;
            ItemType = item.Definition.ItemType;
            IsContainer = item.IsContainer;
        }

        public string Id { get; }
        public Vector2Int Origin { get; }
        public Vector2Int OriginalSize { get; }
        public bool Rotated { get; private set; }
        public Vector2Int Size => Rotated ? new Vector2Int(OriginalSize.y, OriginalSize.x) : OriginalSize;
        public Sprite Icon { get; }
        public int Count { get; }
        public string Name { get; }
        public bool IsGun { get; }
        public bool Chambered { get; }
        public int Rounds { get; }
        public int Capacity { get; }
        public BackpackTag ItemType { get; }
        public bool IsContainer { get; }

        public static ItemDisplaySnapshot Capture(InventoryEntry item) =>
            item == null ? null : new ItemDisplaySnapshot(item);

        /// <summary>重复采样同一库存条目时，视图沿用当前交互绑定。</summary>
        public bool HasSameSource(ItemDisplaySnapshot other) =>
            other != null && sourceIdentity == other.sourceIdentity;

        // 预览只改变方向，复用原快照的只读字段和图标，不重新读取运行时物品。
        public ItemDisplaySnapshot WithRotation(bool rotated)
        {
            if (rotated == Rotated) return this;
            var copy = (ItemDisplaySnapshot)MemberwiseClone();
            copy.Rotated = rotated;
            return copy;
        }
    }

    /// <summary>界面端点投影，包含同一时刻捕获的显示值与规则值。</summary>
    public sealed class ContainerDisplaySnapshot
    {
        private ContainerDisplaySnapshot(ContainerSnapshot source, ulong[] reserved)
        {
            EventSource = source.EventSource;
            var items = new List<ItemDisplaySnapshot>(source.Items.Count);
            foreach (InventoryEntry item in source.Items)
                items.Add(ItemDisplaySnapshot.Capture(item));
            Items = items.AsReadOnly();
            ValidCells = source.ValidCells;
            Rules = LoadoutRuleSnapshot.Capture(source, reserved);
        }

        public string Id => Rules.Id;
        public ContainerKind Kind => Rules.Kind;
        public IReadOnlyList<ItemDisplaySnapshot> Items { get; }
        public IReadOnlyList<Vector2Int> ValidCells { get; }
        public object EventSource { get; }
        public int Revision => Rules.Revision;
        public bool IsSlot => Rules.IsSlot;
        public bool RejectContainers => Rules.RejectContainers;
        public bool IsReady => Rules.IsReady;
        public bool WithdrawalOnly => Rules.WithdrawalOnly;
        public bool IsGroundGrid => Rules.IsGroundGrid;
        public bool IsGroundBody => Rules.IsGroundBody;
        internal LoadoutRuleSnapshot Rules { get; }

        // 首次查询才为本次不可变快照建立占格索引，格线绘制和快捷选位共用。
        private LoadoutGrid index;
        public bool TryGetGrid(out LoadoutGrid grid, out string error)
        {
            error = null;
            grid = index;
            if (grid != null) return true;
            if (IsSlot || ValidCells == null) { error = "容器快照缺少网格。"; return false; }
            if (!LoadoutOperations.ValidateRules(Rules, Rules.Items, out var failure, out var result))
            { error = failure.Reason; return false; }
            index = grid = result;
            return true;
        }

        // 比较位置、权限及嵌套物品规则，识别同版本下的预占变化。
        public bool HasSameState(ContainerDisplaySnapshot other) => other != null
            && ReferenceEquals(EventSource, other.EventSource) && Rules.DependencySignature == other.Rules.DependencySignature;

        public static ContainerDisplaySnapshot Capture(ContainerSnapshot source, ulong[] reserved = null) =>
            source == null ? null : new ContainerDisplaySnapshot(source, reserved);
    }
}
