using System;
using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>预测与提交共用的完整候选状态验证。</summary>
    internal static class LoadoutOperations
    {
        // 预览只取结论。执行方在自己的快照上计算，并把校验过的占格连同条目一起交给端点。
        internal readonly struct Layout
        {
            internal readonly IReadOnlyList<LoadoutRuleItem> Items;
            internal readonly LoadoutGrid Grid;
            internal readonly bool AppendSection;

            internal Layout(IReadOnlyList<LoadoutRuleItem> items, LoadoutGrid grid, bool appendSection = false)
            { Items = items; Grid = grid; AppendSection = appendSection; }
        }

        internal static bool TryEvaluateDetailed(LoadoutRuleSnapshot source, LoadoutRuleSnapshot target,
            LoadoutDropIntent intent, out LoadoutFailure failure) =>
            TryBuildDetailed(source, target, intent, out _, out _, out failure);

        // 新入库的背包必须为空，仓库内整理不改变归属。
        public static bool CanEnterWarehouse(LoadoutRuleSnapshot source, string itemId, out LoadoutFailure failure)
        {
            failure = default;
            if (source.IsWarehouse) return true;
            var item = Find(source.Items, itemId);
            if (item == null) return Fail(LoadoutResultCode.ItemUnavailable, "来源物品已改变。", out failure);
            if (item.ContainerType == ContainerKind.Backpack && item.HasContents)
                return Fail(LoadoutResultCode.AccessDenied, "请先清空背包", out failure);
            return true;
        }

        internal static bool TryBuildDetailed(LoadoutRuleSnapshot source, LoadoutRuleSnapshot target, LoadoutDropIntent intent,
            out Layout from, out Layout to, out LoadoutFailure failure)
        {
            from = to = default;
            failure = default;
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
                // 追加分区不替换原散物格。
                if (!source.IsSlot || source.Items.Count != 1 || intent.IsSwap ||
                    !ValidContainer(moving) || !ValidCell(target, intent.Origin))
                    return Fail(LoadoutResultCode.RuleRejected, "无法在此放下容器。", out failure);
                from = new Layout(Array.Empty<LoadoutRuleItem>(), null);
                to = new Layout(new[] { moving.At(Vector2Int.zero, false) }, null, appendSection: true);
                return true;
            }
            Vector2Int destination = target.IsSlot ? Vector2Int.zero : intent.Origin;
            LoadoutRuleItem placed = moving.At(destination, intent.Rotated);
            if (same && destination == moving.Origin && placed.Rotated == moving.Rotated) return Fail(LoadoutResultCode.InvalidRequest, "物品仍在原位置。", out failure);
            if (previous != null && !target.IsSlot && !Overlap(destination, placed.Size, previous.Origin, previous.Size))
                return Fail(LoadoutResultCode.InvalidRequest, "交换物品不在目标占地内。", out failure);
            var sourceItems = CopyExcept(source.Items, moving.Id, same ? previous?.Id : null);
            var targetItems = same ? sourceItems : CopyExcept(target.Items, previous?.Id, null);
            targetItems.Add(placed);
            if (previous != null) sourceItems.Add(previous.At(source.IsSlot ? Vector2Int.zero : moving.Origin));
            if (!ValidateRules(source, sourceItems, out failure, out var sourceGrid)) return false;
            from = new Layout(sourceItems, sourceGrid);
            if (same) return true;
            if (!ValidateRules(target, targetItems, out failure, out var targetGrid)) return false;
            to = new Layout(targetItems, targetGrid);
            return true;
        }

        internal static bool ValidateRules(LoadoutRuleSnapshot endpoint, IReadOnlyList<LoadoutRuleItem> items,
            out LoadoutFailure failure, out LoadoutGrid grid)
        {
            grid = null;
            failure = default;
            if (endpoint.IsSlot)
            {
                if (items.Count > 1) return Fail(LoadoutResultCode.CapacityExceeded, "物品槽只能保存一个实例。", out failure);
                if (items.Count == 0) return true;
                LoadoutRuleItem item = items[0];
                if (endpoint.IsGroundBody)
                    return ValidContainer(item) && item.ContainerType == endpoint.Kind ||
                        Fail(LoadoutResultCode.RuleRejected, "只能交换同类容器。", out failure);
                if (endpoint.Rule is not { } rule) return Fail(LoadoutResultCode.ConfigurationMismatch, "物品槽未配置标签规则。", out failure);
                if (!ValidItem(item)) return Fail(LoadoutResultCode.SnapshotInvalid, "物品实例数据无效。", out failure);
                return rule.AcceptsSlot(endpoint.Kind, item.ContainerType, item.ValidBody, item.ItemType, item.EquipmentType, out failure);
            }
            // 每个储物区的物品数使用单字节编码。大型物品可以跨多个格，限制条数而非格数。
            if (endpoint.Kind != ContainerKind.None && items.Count > byte.MaxValue)
                return Fail(LoadoutResultCode.CapacityExceeded, "随身容器中的物品数量超过存档上限。", out failure);
            if (!LoadoutGrid.TryCreate(endpoint.ValidCells, out grid, out var error))
                return Fail(LoadoutResultCode.SnapshotInvalid, error, out failure);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (LoadoutRuleItem item in items)
            {
                if (!ValidItem(item) || !ids.Add(item.Id)) return Fail(LoadoutResultCode.SnapshotInvalid, "物品实例数据无效或重复。", out failure);
                if (endpoint.RejectContainers && item.IsContainer) return Fail(LoadoutResultCode.RuleRejected, "该储物容器禁止存放容器物品。", out failure);
                if (endpoint.Rule is { } gridRule && !gridRule.Accepts(item.ItemType, item.EquipmentType, out var reason))
                    return Fail(LoadoutResultCode.RuleRejected, reason, out failure);
                if (!grid.TryFit(item.Origin, item.Size, out error, occupy: true))
                    return Fail(LoadoutResultCode.CapacityExceeded, error, out failure);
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

        private static bool ValidContainer(LoadoutRuleItem item) => ValidItem(item) && item.ValidBody
            && item.ContainerType != ContainerKind.None;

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
        internal static bool Overlap(Vector2Int a, Vector2Int aSize, Vector2Int b, Vector2Int bSize) =>
            (long)a.x < (long)b.x + bSize.x && (long)b.x < (long)a.x + aSize.x
            && (long)a.y < (long)b.y + bSize.y && (long)b.y < (long)a.y + aSize.y;
        private static bool SameId(string first, string second) => string.Equals(first, second, StringComparison.Ordinal);
        private static bool Fail(LoadoutResultCode code, string reason, out LoadoutFailure failure)
        { failure = new LoadoutFailure(code, reason); return false; }

        internal static bool Validate(ContainerSnapshot endpoint, IReadOnlyList<InventoryEntry> items,
            out string error) => Validate(endpoint, items, out error, out _);

        internal static bool Validate(ContainerSnapshot endpoint, IReadOnlyList<InventoryEntry> items,
            out string error, out LoadoutGrid grid)
        {
            LoadoutRuleSnapshot snapshot = LoadoutRuleSnapshot.ForValidation(endpoint, items);
            bool success = ValidateRules(snapshot, snapshot.Items, out LoadoutFailure failure, out grid);
            error = success ? null : failure.Reason;
            return success;
        }
    }
}
