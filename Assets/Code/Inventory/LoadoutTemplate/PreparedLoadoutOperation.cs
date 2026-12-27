using System;
using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    /// <summary>规则候选与模型回写分离，提交前重新核对全部参与者及规则依赖。</summary>
    internal sealed class PreparedLoadoutOperation
    {
        // 未直接写入的内格也可能随本体一起变更，读依赖与实际写入分别记录。
        private readonly Dictionary<ILoadoutEndpoint, LoadoutRuleSnapshot> dependencies = new();
        private readonly Dictionary<ILoadoutEndpoint, object> states = new();
        private bool committed;

        internal bool Writes(ILoadoutEndpoint endpoint) => states.ContainsKey(endpoint);
        internal int CountWrites(LootSource source)
        {
            int count = 0;
            foreach (var endpoint in states.Keys)
                if (source.Owns(endpoint)) count++;
            return count;
        }

        internal LoadoutRuleSnapshot Observe(ILoadoutEndpoint endpoint, ContainerSnapshot snapshot = null)
        {
            if (!dependencies.TryGetValue(endpoint, out var rule))
            {
                rule = LoadoutRuleSnapshot.CaptureEndpoint(endpoint, snapshot ?? endpoint.Snapshot);
                dependencies.Add(endpoint, rule);
            }
            return rule;
        }

        // 直接改装、消耗及遗物移交没有拖放结果，按本次工作副本生成最终布局。
        internal bool TryWrite(ILoadoutEndpoint endpoint, IReadOnlyList<InventoryEntry> items, out LoadoutFailure failure)
        {
            var snapshot = endpoint.Snapshot;
            var candidate = LoadoutRuleSnapshot.ForValidation(snapshot, items);
            if (!LoadoutOperations.ValidateRules(candidate, candidate.Items, out failure, out var grid)) return false;
            return Stage(endpoint, items, grid, false, out failure);
        }

        // 仅接收本次权威求值的结果，不重新建格。空槽对应 null，字典中的键才表示写入。
        private bool Stage(ILoadoutEndpoint endpoint, IReadOnlyList<InventoryEntry> items,
            LoadoutGrid layout, bool appendSection, out LoadoutFailure failure)
        {
            var rule = Observe(endpoint);
            if (!rule.IsReady) return Fail(LoadoutResultCode.NotReady, "库存端点当前不可用。", out failure);
            if (rule.Revision == int.MaxValue ||
                endpoint is LoadoutSlotEndpoint slot && slot.Storage != null && Observe(slot.Storage).Revision == int.MaxValue)
                return Fail(LoadoutResultCode.RevisionConflict, "库存端点版本已达到上限。", out failure);
            // 读写内格也依赖穿戴的本体。地面分区由来源统一计版并整页同步。
            if (endpoint is StorageEndpoint grid) Observe(grid.Body);
            object state;
            if (appendSection || endpoint is LootEndpoint && rule.IsSlot && items.Count != 0)
            {
                if (endpoint is not LootEndpoint loot || items.Count != 1)
                    return Fail(LoadoutResultCode.SnapshotInvalid, "地面容器分区无效。", out failure);
                if (!loot.TryPrepareBody(items[0], out var section, out string error))
                    return Fail(LoadoutResultCode.RuleRejected, error, out failure);
                state = section;
            }
            else if (rule.IsSlot) state = items.Count == 0 ? null : items[0].At(UnityEngine.Vector2Int.zero);
            else state = new BackpackContainerData.PreparedContents(items as List<InventoryEntry> ?? new List<InventoryEntry>(items), layout);
            states.Add(endpoint, state);
            failure = default;
            return true;
        }

        // 移动只投影规则验证过的条目。整包落地由地面端点转换成新的分区。
        internal bool TryMove(ILoadoutEndpoint source, ILoadoutEndpoint target, LoadoutDropIntent intent,
            out LoadoutFailure failure)
        {
            using var sample = LoadoutProfiler.Prepare.Auto();
            bool same = ReferenceEquals(source, target);
            var sourceDisplay = source.Snapshot;
            var targetDisplay = same ? sourceDisplay : target.Snapshot;
            var sourceRules = Observe(source, sourceDisplay);
            var targetRules = same ? sourceRules : Observe(target, targetDisplay);
            if (!same && sourceRules.EndpointToken == targetRules.EndpointToken)
                return Fail(LoadoutResultCode.SnapshotInvalid, "不同端点不能共用事件身份。", out failure);
            if (!LoadoutOperations.TryBuildDetailed(sourceRules, targetRules, intent, out var from, out var to, out failure))
                return false;
            var originals = new Dictionary<string, InventoryEntry>(StringComparer.Ordinal);
            foreach (var item in sourceDisplay.Items) originals.Add(item.Id, item);
            if (!same)
                foreach (var item in targetDisplay.Items) originals.Add(item.Id, item);
            return Project(source, from, out failure) && (same || Project(target, to, out failure));

            bool Project(ILoadoutEndpoint endpoint, LoadoutOperations.Layout result, out LoadoutFailure error)
            {
                var entries = new List<InventoryEntry>(result.Items.Count);
                foreach (var item in result.Items)
                    entries.Add(originals[item.Id].Place(item.Origin, item.Rotated));
                return Stage(endpoint, entries, result.Grid, result.AppendSection, out error);
            }
        }

        internal bool ValidateDependencies(out LoadoutFailure failure)
        {
            foreach (var dependency in dependencies)
                if (dependency.Key == null || dependency.Value == null || !dependency.Value.Matches(dependency.Key, dependency.Key.Snapshot))
                    return Fail(LoadoutResultCode.RevisionConflict, "库存参与者、预占或规则依赖已改变。", out failure);
            failure = default;
            return true;
        }

        // 复核依赖并写入已准备的端点与模型变更。
        internal bool TryCommit(out int slots, out int bodies, out LoadoutFailure failure)
        {
            using var sample = LoadoutProfiler.Commit.Auto();
            slots = bodies = 0;
            if (committed) return Fail(LoadoutResultCode.InvalidRequest, "库存操作已提交。", out failure);
            if (!ValidateDependencies(out failure)) return false;
            // 内格改动也影响本体的入库资格，但不改变穿戴外观。外部来源独立通知。
            foreach (var state in states)
            {
                state.Key.Commit(state.Value);
                if (state.Key is LoadoutSlotEndpoint body) bodies |= LoadoutCommitRecord.Bit(body.SlotId);
                else if (state.Key is StorageEndpoint grid) slots |= LoadoutCommitRecord.Bit(grid.Body.SlotId);
            }
            slots |= bodies;
            committed = true;
            return true;
        }

        private static bool Fail(LoadoutResultCode code, string reason, out LoadoutFailure failure)
        { failure = new LoadoutFailure(code, reason); return false; }
    }
}
