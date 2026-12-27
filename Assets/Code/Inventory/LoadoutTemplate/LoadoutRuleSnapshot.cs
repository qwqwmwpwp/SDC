using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using RPG4.Backpack.Core;
using RPG4.Backpack.Items;
using UnityEngine;
using static RPG4.LoadoutTemplate.LoadoutRuleSnapshot;

namespace RPG4.LoadoutTemplate
{
    /// <summary>规则计算的值快照。捕获边界之外不保存展示资产、运行物品或储物模型引用。</summary>
    internal sealed class LoadoutRuleSnapshot
    {
        private sealed class EndpointIdentity
        {
            internal readonly long Value = Interlocked.Increment(ref nextIdentity);
        }
        private static long nextIdentity;
        private static readonly ConditionalWeakTable<object, EndpointIdentity> identities =
            new ConditionalWeakTable<object, EndpointIdentity>();

        private LoadoutRuleSnapshot(ContainerSnapshot source, IEnumerable<InventoryEntry> items,
            object endpointIdentity = null, ulong[] reserved = null, bool trackDependencies = true)
        {
            Id = source.Id; Revision = source.Revision; Kind = source.Kind;
            if (trackDependencies) EndpointToken = IdentityOf(endpointIdentity ?? source.EventSource ?? source);
            IsSlot = source.IsSlot; IsReady = source.IsReady; WithdrawalOnly = source.WithdrawalOnly;
            IsWarehouse = source.IsWarehouse;
            IsGround = source.IsGround;
            RejectContainers = source.RejectContainers;
            if (source.Rule) Rule = source.Rule.GetConstraint(snapshot: trackDependencies);
            ValidCells = source.ValidCells ?? Array.Empty<Vector2Int>();
            // 只为需要复核的原始状态生成一份签名。摆放候选仍做完整规则校验。
            var signature = trackDependencies ? BeginSignature() : null;
            var captured = new List<LoadoutRuleItem>();
            HashSet<BackpackContainerData> visited = null;
            foreach (var item in items)
            {
                if (item?.Storage != null) visited ??= new HashSet<BackpackContainerData>();
                captured.Add(LoadoutRuleItem.Capture(item, visited, reserved ?? source.Reserved, signature));
            }
            Items = captured.AsReadOnly();
            DependencySignature = signature?.ToString();
        }

        public string Id { get; }
        public int Revision { get; }
        public long EndpointToken { get; }
        public ContainerKind Kind { get; }
        public bool IsSlot { get; }
        public bool IsReady { get; }
        public bool WithdrawalOnly { get; }
        public bool IsWarehouse { get; }
        internal bool IsGround { get; }
        public bool IsGroundGrid => IsGround && !IsSlot && Kind == ContainerKind.None;
        public bool IsGroundBody => IsGround && IsSlot;
        public bool RejectContainers { get; }
        public LoadoutRuleConstraint? Rule { get; }
        public IReadOnlyList<Vector2Int> ValidCells { get; }
        public IReadOnlyList<LoadoutRuleItem> Items { get; }
        internal string DependencySignature { get; }

        public static LoadoutRuleSnapshot Capture(ContainerSnapshot source, ulong[] reserved = null) => source == null ? null
            : new LoadoutRuleSnapshot(source, source.Items, reserved: reserved);

        internal static LoadoutRuleSnapshot ForValidation(ContainerSnapshot source, IEnumerable<InventoryEntry> items) =>
            new LoadoutRuleSnapshot(source, items, trackDependencies: false);

        internal static LoadoutRuleSnapshot CaptureEndpoint(ILoadoutEndpoint endpoint, ContainerSnapshot snapshot) =>
            snapshot == null ? null : new LoadoutRuleSnapshot(snapshot, snapshot.Items, endpoint.EventSource ?? endpoint);

        internal bool Matches(ILoadoutEndpoint endpoint, ContainerSnapshot current)
        {
            LoadoutRuleSnapshot captured = CaptureEndpoint(endpoint, current);
            return captured != null && EndpointToken == captured.EndpointToken
                && string.Equals(DependencySignature, captured.DependencySignature, StringComparison.Ordinal);
        }

        private StringBuilder BeginSignature()
        {
            var result = new StringBuilder();
            Append(result, Id); Append(result, Revision); Append(result, Kind); Append(result, IsSlot);
            Append(result, IsReady); Append(result, WithdrawalOnly); Append(result, IsWarehouse); Append(result, IsGround);
            Append(result, RejectContainers);
            Append(result, Rule.HasValue);
            if (Rule is { } rule)
            {
                Append(result, rule.Source); Append(result, rule.Match);
                Append(result, rule.Allowed.Count);
                foreach (var tag in rule.Allowed) Append(result, tag.Name);
                Append(result, rule.Denied.Count);
                foreach (var tag in rule.Denied) Append(result, tag.Name);
            }
            Append(result, ValidCells.Count);
            foreach (var cell in ValidCells) { Append(result, cell.x); Append(result, cell.y); }
            return result;
        }

        internal static long IdentityOf(object value) => identities.GetValue(value, _ => new EndpointIdentity()).Value;

        internal static void Append(StringBuilder result, object value)
        {
            string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            result.Append(text.Length).Append(':').Append(text).Append(';');
        }
    }

    // 读档、恢复和副本立即使用配置。只有跨阶段持有的快照才需要复制标签。
    internal readonly struct LoadoutRuleConstraint
    {
        internal LoadoutRuleConstraint(LoadoutTagSource source, LoadoutTagMatch match,
            BackpackTag[] allowed, BackpackTag[] denied, bool snapshot)
        {
            Source = source; Match = match;
            Allowed = Read(allowed);
            Denied = Read(denied);

            IReadOnlyList<BackpackTag> Read(BackpackTag[] values)
            {
                if (values == null || values.Length == 0) return Array.Empty<BackpackTag>();
                return snapshot ? Array.AsReadOnly((BackpackTag[])values.Clone()) : values;
            }
        }
        public LoadoutTagSource Source { get; }
        public LoadoutTagMatch Match { get; }
        public IReadOnlyList<BackpackTag> Allowed { get; }
        public IReadOnlyList<BackpackTag> Denied { get; }

        // 角色穿戴要求类别和标签同时相符。网格与地面分区各自管理存取限制。
        internal bool AcceptsSlot(ContainerKind expected, ContainerKind actual, bool validBody,
            BackpackTag itemType, BackpackTag equipmentType, out LoadoutFailure failure)
        {
            if (expected != actual)
                failure = new LoadoutFailure(LoadoutResultCode.RuleRejected, "物品类别与装备槽不符。");
            else if (!validBody)
                failure = new LoadoutFailure(LoadoutResultCode.SnapshotInvalid, "容器本体必须独立且关联同类内格。");
            else if (!Accepts(itemType, equipmentType, out string reason))
                failure = new LoadoutFailure(LoadoutResultCode.RuleRejected, reason);
            else
            {
                failure = default;
                return true;
            }
            return false;
        }

        // 对显示快照和实际库存使用相同的标签匹配规则。
        internal bool Accepts(BackpackTag itemType, BackpackTag equipmentType, out string reason)
        {
            reason = null;
            BackpackTag item = Source == LoadoutTagSource.ItemType ? itemType : equipmentType;
            for (int i = 0; i < Denied.Count; i++)
                if (Matches(item, Denied[i], Match)) { reason = "物品标签命中禁止规则。"; return false; }
            for (int i = 0; i < Allowed.Count; i++)
                if (Matches(item, Allowed[i], Match)) return true;
            reason = "物品标签不符合该槽位的接收规则。";
            return false;
        }

        // 按配置选择精确或层级匹配。
        private static bool Matches(BackpackTag item, BackpackTag rule, LoadoutTagMatch match) => match == LoadoutTagMatch.Exact
            ? item.MatchesTagExact(rule) : item.MatchesTag(rule);
    }

    internal sealed class LoadoutRuleItem
    {
        private LoadoutRuleItem(InventoryEntry item, HashSet<BackpackContainerData> visited, ulong[] reservations,
            StringBuilder signature)
        {
            Id = item.Id; Count = item.Count; Origin = item.Origin;
            OriginalSize = item.OriginalSize; Rotated = item.Rotated; ContainerType = item.ContainerType;
            ItemType = item.Definition.ItemType; EquipmentType = item.Definition.EquipmentType;
            if (signature != null)
            {
                Append(signature, Id); Append(signature, item.DefinitionId); Append(signature, Count);
                Append(signature, Origin.x); Append(signature, Origin.y); Append(signature, Rotated);
                Append(signature, OriginalSize.x); Append(signature, OriginalSize.y);
                Append(signature, ContainerType); Append(signature, ItemType.Name); Append(signature, EquipmentType.Name);
            }

            RuntimeValid = item.RuntimeItem == null;
            if (item.RuntimeItem != null)
                foreach (var node in ItemAssemblyTraversal.Enumerate(item.RuntimeItem))
                {
                    if (reservations != null && Array.IndexOf(reservations, node.ItemId.Value) >= 0) Reserved = true;
                    if (signature == null && node != item.RuntimeItem) continue;
                    var size = InventoryEntry.RuntimeSize(node);
                    if (node == item.RuntimeItem)
                        RuntimeValid = node.ItemId.IsValid && node.StackCount == Count && size == OriginalSize;
                    if (signature == null) continue;
                    Append(signature, IdentityOf(node)); Append(signature, node.ItemId.Value);
                    Append(signature, node.ParentItem?.ItemId.Value ?? 0UL);
                    Append(signature, node.Revision); Append(signature, node.StructureRevision);
                    Append(signature, node.StackCount); Append(signature, node.ItemType.Name);
                    Append(signature, size.x); Append(signature, size.y);
                }

            // 内装只参与预占、储物有效性和版本复核，不在本体上再保留一份物品列表。
            var storage = item.Storage;
            HasStorage = storage != null;
            ValidBody = item.HasMatchingStorage;
            HasContents = storage != null && storage.Items.Count > 0;
            StorageValid = storage == null || visited.Add(storage);
            if (signature != null)
            {
                Append(signature, "storage"); Append(signature, HasStorage);
                Append(signature, storage?.Id); Append(signature, storage?.Revision ?? 0);
            }
            if (storage != null && StorageValid)
            {
                if (signature != null)
                {
                    Append(signature, IdentityOf(storage)); Append(signature, storage.Kind);
                    Append(signature, storage.RejectContainers); Append(signature, storage.ValidCells.Count);
                    foreach (var cell in storage.ValidCells) { Append(signature, cell.x); Append(signature, cell.y); }
                    Append(signature, storage.Items.Count);
                }
                foreach (var child in storage.Items)
                {
                    var captured = Capture(child, visited, reservations, signature);
                    if (captured?.Reserved == true) Reserved = true;
                    if (captured?.StorageValid != true) StorageValid = false;
                }
                visited.Remove(storage);
            }
            if (signature != null)
            {
                Append(signature, RuntimeValid); Append(signature, Reserved); Append(signature, StorageValid);
            }
        }

        public string Id { get; }
        public int Count { get; }
        public Vector2Int Origin { get; private set; }
        private Vector2Int OriginalSize { get; }
        public bool Rotated { get; private set; }
        public Vector2Int Size => Rotated ? new Vector2Int(OriginalSize.y, OriginalSize.x) : OriginalSize;
        public ContainerKind ContainerType { get; }
        public BackpackTag ItemType { get; }
        public BackpackTag EquipmentType { get; }
        public bool IsContainer => ContainerType != ContainerKind.None || HasStorage;
        private bool HasStorage { get; }
        internal bool ValidBody { get; }
        public bool HasContents { get; }
        public bool Reserved { get; }
        internal bool RuntimeValid { get; }
        internal bool StorageValid { get; }

        internal static LoadoutRuleItem Capture(InventoryEntry item, HashSet<BackpackContainerData> visited,
            ulong[] reservations = null, StringBuilder signature = null)
        {
            if (signature != null) Append(signature, item != null);
            return item == null ? null : new LoadoutRuleItem(item, visited, reservations, signature);
        }

        internal LoadoutRuleItem At(Vector2Int origin, bool? rotated = null)
        {
            var copy = (LoadoutRuleItem)MemberwiseClone();
            copy.Origin = origin;
            copy.Rotated = rotated ?? Rotated;
            return copy;
        }
    }
}
