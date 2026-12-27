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
        private readonly bool selectedWeaponChanged;
        private bool committed;

        internal PreparedLoadoutOperation(bool selectedWeaponChanged = false) =>
            this.selectedWeaponChanged = selectedWeaponChanged;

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

        // 清空槽的准备结果可以是 null，字典中的键才表示发生了写入。
        internal bool TryWrite(ILoadoutEndpoint endpoint, IReadOnlyList<InventoryEntry> items, out LoadoutFailure failure)
        {
            if (Observe(endpoint).Revision == int.MaxValue ||
                endpoint is LoadoutSlotEndpoint slot && slot.Storage != null && Observe(slot.Storage).Revision == int.MaxValue)
                return Fail(LoadoutResultCode.RevisionConflict, "库存端点版本已达到上限。", out failure);
            // 读写内格也依赖穿戴的本体。地面分区由来源统一计版并整页同步。
            if (endpoint is StorageEndpoint grid) Observe(grid.Body);
            if (!endpoint.TryPrepare(items, out var state, out string error))
                return Fail(LoadoutResultCode.RuleRejected, error, out failure);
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
            if (!LoadoutOperations.TryBuildDetailed(sourceRules, targetRules, intent,
                out var sourceItems, out var targetItems, out failure)) return false;

            // 只在回写边界取回模型关联，规则计算已经只使用冻结值。
            var originals = new Dictionary<string, InventoryEntry>(StringComparer.Ordinal);
            foreach (InventoryEntry item in sourceDisplay.Items) originals.Add(item.Id, item);
            if (!same)
                foreach (InventoryEntry item in targetDisplay.Items) originals.Add(item.Id, item);
            return TryWrite(source, Project(sourceItems, originals), out failure) &&
                (same || TryWrite(target, Project(targetItems, originals), out failure));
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
        internal bool TryCommit(LoadoutOperationChannel channel, out LoadoutCommitRecord record, out LoadoutFailure failure)
        {
            using var sample = LoadoutProfiler.Commit.Auto();
            record = null;
            if (committed) return Fail(LoadoutResultCode.InvalidRequest, "库存操作已提交。", out failure);
            if (!ValidateDependencies(out failure)) return false;
            // 所有端点在这里完成内部写入。整笔事务成功后由协调器按提交顺序通知。
            foreach (var state in states) state.Key.Commit(state.Value);
            committed = true;
            var changes = new List<LoadoutEndpointChange>(states.Count);
            foreach (var dependency in dependencies)
            {
                ContainerSnapshot after = dependency.Key.Snapshot;
                if (!Writes(dependency.Key) && dependency.Value.Matches(dependency.Key, after)) continue;
                changes.Add(new LoadoutEndpointChange(dependency.Value.Id, dependency.Value.Revision, after.Revision));
                if (!string.Equals(dependency.Value.Id, after.Id, StringComparison.Ordinal))
                    changes.Add(new LoadoutEndpointChange(after.Id, dependency.Value.Revision, after.Revision));
            }
            record = new LoadoutCommitRecord(channel, changes.AsReadOnly(),
                runtimeItemsChanged: !selectedWeaponChanged, selectedWeaponChanged: selectedWeaponChanged);
            return true;
        }

        private static List<InventoryEntry> Project(IEnumerable<LoadoutRuleItem> items,
            Dictionary<string, InventoryEntry> originals)
        {
            var result = new List<InventoryEntry>();
            foreach (LoadoutRuleItem item in items)
                result.Add(originals[item.Id].Place(item.Origin, item.Rotated));
            return result;
        }

        private static bool Fail(LoadoutResultCode code, string reason, out LoadoutFailure failure)
        { failure = new LoadoutFailure(code, reason); return false; }
    }
}
