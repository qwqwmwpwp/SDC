using System;

namespace RPG4.LoadoutTemplate
{
    // 维护本角色的库存版本、操作提交和有序发布。
    public sealed partial class RoleInventory
    {
        private LoadoutCommitCoordinator commitCoordinator;
        internal LoadoutCommitCoordinator CommitCoordinator => commitCoordinator
            ?? (commitCoordinator = new LoadoutCommitCoordinator(this));

        // 根据提交的端点编号判断手持装备是否需要同步，避免为筛选通知创建显示快照。
        public bool AffectsEquippedWeapon(LoadoutCommitRecord commit)
        {
            if (commit.IsShotDelta) return false;
            if (commit.SelectedWeaponChanged || !commit.DetailsComplete
                || commit.RuntimeItemsChanged && commit.Changes.Count == 0) return true;
            foreach (var slot in WeaponFallbackOrder)
            {
                string endpoint = GetRoleSlot(slot)?.Id;
                foreach (LoadoutEndpointChange change in commit.Changes)
                    if (change.EndpointId == endpoint) return true;
            }
            return false;
        }

        internal LoadoutStateVersion CaptureStateVersion(LootSource source = null) => CommitCoordinator.Capture(source);

        private void PublishRuntimeTransaction(LoadoutCommitRecord commit, Action publishExternal)
        {
            CommitCoordinator.Queue(commit, publishExternal);
            CommitCoordinator.Flush();
        }

        // 只从当前角色和本次可访问的来源解析意图，调用者不能直接传入任意写入端点。
        internal LoadoutFailure CommitTransfer(LoadoutDropIntent intent, LootSource source, out LoadoutCommitRecord commit)
        {
            commit = null;
            if (!IsAuthority || !IsActive)
                return new LoadoutFailure(LoadoutResultCode.AccessDenied, "角色库存当前不可修改。");
            if (!CommitCoordinator.TryEnter(out var transaction, out var failure)) return failure;
            using (transaction)
            {
                var from = source?.FindActive(intent.SourceContainerId);
                var to = source?.FindActive(intent.TargetContainerId);
                if (from == null && to == null) source = null;
                if (from == null || to == null)
                {
                    foreach (var slot in OwnedSlots)
                    {
                        from ??= slot.Resolve(intent.SourceContainerId);
                        to ??= slot.Resolve(intent.TargetContainerId);
                        if (from != null && to != null) break;
                    }
                }
                if (from == null || to == null)
                    return new LoadoutFailure(LoadoutResultCode.AccessDenied, "来源或目标不属于本次库存操作。");

                var channel = source == null ? LoadoutOperationChannel.Inventory : LoadoutOperationChannel.Loot;
                var before = CaptureStateVersion(source);
                var operation = new PreparedLoadoutOperation();
                if (!operation.TryMove(from, to, intent, out failure)) return failure;
                if (!CommitCoordinator.TryCommit(operation, channel, before, source, out commit, out failure)) return failure;
                // 当前请求的回执先交由会话保存，外部通知可能立即触发翻页。
                CommitCoordinator.Queue(commit, source == null ? null : source.Publish);
                return default;
            }
        }
    }
}
