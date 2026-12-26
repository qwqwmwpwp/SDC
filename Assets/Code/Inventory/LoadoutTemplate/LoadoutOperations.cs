using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>预测与提交共用的完整候选状态验证。</summary>
    public static class LoadoutOperations
    {
        public static bool TryEvaluateDetailed(LoadoutRuleSnapshot source, LoadoutRuleSnapshot target,
            LoadoutDropIntent intent, out LoadoutFailure failure) =>
            TryBuildDetailed(source, target, intent, out _, out _, out failure);

        // 仅限制新入库的背包，允许旧档中的非空背包继续整理和取出。
        public static bool CanEnterWarehouse(LoadoutRuleSnapshot source, string itemId, out LoadoutFailure failure)
        {
            failure = default;
            if (source.IsWarehouse) return true;
            var item = Find(source.Items, itemId);
            if (item == null) return Fail(LoadoutResultCode.ItemUnavailable, "来源物品已改变。", out failure);
            if (item.ContainerType == ContainerKind.Backpack && item.StorageItems.Count != 0)
                return Fail(LoadoutResultCode.AccessDenied, "请先清空背包", out failure);
            return true;
        }

        internal static bool TryBuildDetailed(LoadoutRuleSnapshot source, LoadoutRuleSnapshot target, LoadoutDropIntent intent,
            out List<LoadoutRuleItem> sourceItems, out List<LoadoutRuleItem> targetItems, out LoadoutFailure failure)
        {
            sourceItems = null; targetItems = null; failure = default;
            if (source == null || target == null || !source.IsReady || !target.IsReady)
                return Fail(LoadoutResultCode.NotReady, "来源或目标当前不可用。", out failure);
            bool same = source.EndpointToken == target.EndpointToken;
            if (same && !string.Equals(source.DependencySignature, target.DependencySignature, StringComparison.Ordinal))
                return Fail(LoadoutResultCode.RevisionConflict, "同一端点的来源与目标快照不一致。", out failure);
            var identities = new HashSet<string>(StringComparer.Ordinal);
            if (!ValidateItemIdentities(source.Items, identities, out failure)
                || !same && !ValidateItemIdentities(target.Items, identities, out failure)) return false;
            if (!SameId(source.Id, intent.SourceContainerId) || !SameId(target.Id, intent.TargetContainerId)
                || source.Revision != intent.SourceVersion || target.Revision != intent.TargetVersion)
                return Fail(LoadoutResultCode.RevisionConflict, "端点身份或版本已改变。", out failure);
            if (!same && SameId(source.Id, target.Id)) return Fail(LoadoutResultCode.SnapshotInvalid, "不同端点不能使用相同实例编号。", out failure);
            LoadoutRuleItem moving = Find(source.Items, intent.ItemId);
            if (moving == null || moving.Origin != intent.SourceOrigin)
                return Fail(LoadoutResultCode.ItemUnavailable, "来源物品或位置已改变。", out failure);
            LoadoutRuleItem previous = intent.IsSwap ? Find(target.Items, intent.TargetItemId) : null;
            if (moving.Reserved || previous != null && previous.Reserved)
                return Fail(LoadoutResultCode.ItemReserved, "物品或容器内的消耗品正被使用动作占用。", out failure);
            if (intent.IsSwap && (previous == null || previous.Origin != intent.TargetItemOrigin || SameId(previous.Id, moving.Id)))
                return Fail(LoadoutResultCode.ItemUnavailable, "交换目标已改变。", out failure);
            if (target.WithdrawalOnly) return Fail(LoadoutResultCode.AccessDenied, "此处只能拾取，丢弃请切换到附近地面。", out failure);
            if (!same && source.WithdrawalOnly && intent.IsSwap) return Fail(LoadoutResultCode.AccessDenied, "拾取战利品需要空目标，不能交换。", out failure);
            if (target.IsGround && moving.ContainerType is ContainerKind.SafeBox or ContainerKind.Pocket ||
                source.IsGround && previous?.ContainerType is ContainerKind.SafeBox or ContainerKind.Pocket)
                return Fail(LoadoutResultCode.AccessDenied, "口袋和保险箱本体不能丢弃。", out failure);
            if (target.IsWarehouse && !CanEnterWarehouse(source, moving.Id, out failure)) return false;
            if (source.IsWarehouse && previous != null && !CanEnterWarehouse(target, previous.Id, out failure)) return false;
            // 地面本体只能和角色装备槽交接，不能把它再次丢到同一堆，或拿散物换整包。
            if (source.IsGroundBody && (!target.IsSlot || target.IsGround) ||
                target.IsGroundBody && (!source.IsSlot || source.IsGround))
                return Fail(LoadoutResultCode.RuleRejected, "请将容器拖到对应的装备槽。", out failure);
            if (target.IsGroundGrid && moving.IsContainer)
            {
                // 地面只提供落点。目标候选是新分区的本体，不覆盖原有散物，也不检查背包占地。
                if (!source.IsSlot || source.Items.Count != 1 || intent.IsSwap ||
                    !ValidContainer(moving) || !ValidCell(target, intent.Origin))
                    return Fail(LoadoutResultCode.RuleRejected, "无法在此放下容器。", out failure);
                sourceItems = new List<LoadoutRuleItem>();
                targetItems = new List<LoadoutRuleItem> { moving.At(Vector2Int.zero, false) };
                return true;
            }
            Vector2Int destination = target.IsSlot ? Vector2Int.zero : intent.Origin;
            LoadoutRuleItem placed = moving.At(destination, intent.Rotated);
            if (same && destination == moving.Origin && placed.Rotated == moving.Rotated) return Fail(LoadoutResultCode.InvalidRequest, "物品仍在原位置。", out failure);
            if (previous != null && !target.IsSlot && !Overlap(destination, placed.Size, previous.Origin, previous.Size))
                return Fail(LoadoutResultCode.InvalidRequest, "交换物品不在目标占地内。", out failure);
            sourceItems = CopyExcept(source.Items, moving.Id, same ? previous?.Id : null);
            targetItems = same ? sourceItems : CopyExcept(target.Items, previous?.Id, null);
            targetItems.Add(placed);
            if (previous != null) sourceItems.Add(previous.At(source.IsSlot ? Vector2Int.zero : moving.Origin));
            if (!ValidateRules(source, sourceItems, out failure)) return false;
            return same || ValidateRules(target, targetItems, out failure);
        }

        internal static bool ValidateRules(LoadoutRuleSnapshot endpoint, IReadOnlyList<LoadoutRuleItem> items, out LoadoutFailure failure)
        {
            failure = default;
            if (endpoint.IsSlot)
            {
                if (items.Count > 1) return Fail(LoadoutResultCode.CapacityExceeded, "物品槽只能保存一个实例。", out failure);
                if (items.Count == 0) return true;
                LoadoutRuleItem item = items[0];
                if (endpoint.IsGroundBody)
                    return ValidContainer(item) && item.ContainerType == endpoint.Kind ||
                        Fail(LoadoutResultCode.RuleRejected, "只能交换同类容器。", out failure);
                if (endpoint.Rule == null) return Fail(LoadoutResultCode.ConfigurationMismatch, "物品槽未配置标签规则。", out failure);
                if (!ValidItem(item)) return Fail(LoadoutResultCode.SnapshotInvalid, "物品实例数据无效。", out failure);
                if (item.IsContainer && (!item.HasStorage || item.Count != 1))
                    return Fail(LoadoutResultCode.SnapshotInvalid, "容器物品必须关联一个独立储物实例且不可堆叠。", out failure);
                return Accepts(endpoint.Rule, item, out failure);
            }
            var valid = new HashSet<Vector2Int>();
            foreach (Vector2Int cell in endpoint.ValidCells ?? Array.Empty<Vector2Int>())
                if (!BackpackContainerData.IsSupportedCoordinate(cell) || !valid.Add(cell))
                    return Fail(LoadoutResultCode.SnapshotInvalid, "容器有效格坐标无效或重复；列坐标必须在 0 到 4 之间。", out failure);
            var occupied = new HashSet<Vector2Int>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadoutRuleItem item in items)
            {
                if (!ValidItem(item) || !ids.Add(item.Id)) return Fail(LoadoutResultCode.SnapshotInvalid, "物品实例数据无效或重复。", out failure);
                if (endpoint.RejectContainers && item.IsContainer) return Fail(LoadoutResultCode.RuleRejected, "该储物容器禁止存放容器物品。", out failure);
                if (endpoint.Rule != null && !Accepts(endpoint.Rule, item, out failure)) return false;
                if ((long)item.Origin.x + item.Size.x > BackpackContainerData.MaxColumns)
                    return Fail(LoadoutResultCode.CapacityExceeded, "物品占地超出容器最多 5 列的边界。", out failure);
                if ((long)item.Size.x * item.Size.y > valid.Count) return Fail(LoadoutResultCode.CapacityExceeded, "物品占地超过容器容量。", out failure);
                for (int y = 0; y < item.Size.y; y++)
                for (int x = 0; x < item.Size.x; x++)
                {
                    var cell = item.Origin + new Vector2Int(x, y);
                    if (!valid.Contains(cell)) return Fail(LoadoutResultCode.CapacityExceeded, "物品覆盖无效格或超出容器边界。", out failure);
                    if (!occupied.Add(cell)) return Fail(LoadoutResultCode.CapacityExceeded, "物品占地重叠。", out failure);
                }
            }
            return true;
        }

        private static bool ValidateItemIdentities(IReadOnlyList<LoadoutRuleItem> items, HashSet<string> ids,
            out LoadoutFailure failure)
        {
            foreach (LoadoutRuleItem item in items)
                if (item == null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id))
                    return Fail(LoadoutResultCode.SnapshotInvalid, "物品实例数据无效或重复。", out failure);
            failure = default;
            return true;
        }

        private static bool ValidCell(LoadoutRuleSnapshot target, Vector2Int origin)
        {
            foreach (var cell in target.ValidCells) if (cell == origin) return true;
            return false;
        }

        private static bool ValidContainer(LoadoutRuleItem item) => ValidItem(item) && item.HasStorage
            && item.Count == 1 && item.ContainerType != ContainerKind.None;

        private static bool ValidItem(LoadoutRuleItem item) => item != null && !string.IsNullOrWhiteSpace(item.Id)
            && item.RuntimeValid && item.StorageValid
            && item.Count > 0 && item.Size.x > 0 && item.Size.y > 0 && item.Origin.x >= 0 && item.Origin.y >= 0
            && (long)item.Origin.x + item.Size.x <= int.MaxValue && (long)item.Origin.y + item.Size.y <= int.MaxValue;
        private static LoadoutRuleItem Find(IReadOnlyList<LoadoutRuleItem> items, string id)
        {
            foreach (LoadoutRuleItem item in items) if (item != null && SameId(item.Id, id)) return item;
            return null;
        }
        private static List<LoadoutRuleItem> CopyExcept(IReadOnlyList<LoadoutRuleItem> items, string first, string second)
        {
            var result = new List<LoadoutRuleItem>();
            foreach (LoadoutRuleItem item in items) if (item != null && !SameId(item.Id, first) && !SameId(item.Id, second)) result.Add(item);
            return result;
        }
        private static bool Overlap(Vector2Int a, Vector2Int aSize, Vector2Int b, Vector2Int bSize) =>
            (long)a.x < (long)b.x + bSize.x && (long)b.x < (long)a.x + aSize.x
            && (long)a.y < (long)b.y + bSize.y && (long)b.y < (long)a.y + aSize.y;
        private static bool SameId(string first, string second) => string.Equals(first, second, StringComparison.Ordinal);
        private static bool Fail(LoadoutResultCode code, string reason, out LoadoutFailure failure)
        { failure = new LoadoutFailure(code, reason); return false; }

        private static bool Accepts(LoadoutRuleConstraint rule, LoadoutRuleItem item, out LoadoutFailure failure)
        {
            if (!rule.Accepts(item.ItemType, item.EquipmentType, out string reason))
                return Fail(LoadoutResultCode.RuleRejected, reason, out failure);
            failure = default;
            return true;
        }

        internal static bool Validate(ContainerSnapshot endpoint, IReadOnlyList<ItemDisplayData> items, out string error)
        {
            LoadoutRuleSnapshot snapshot = LoadoutRuleSnapshot.Capture(endpoint, items);
            bool success = ValidateRules(snapshot, snapshot.Items, out LoadoutFailure failure);
            error = success ? null : failure.Reason;
            return success;
        }
    }
}
