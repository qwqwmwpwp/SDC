using System;
using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    // 维护本角色的库存版本、操作提交和有序发布。
    public sealed partial class RoleLoadoutController
    {
        private LoadoutCommitCoordinator commitCoordinator;
        internal LoadoutCommitCoordinator CommitCoordinator => commitCoordinator
            ?? (commitCoordinator = new LoadoutCommitCoordinator(this));

        public event Action<LoadoutCommitRecord> Committed
        {
            add { CommitCoordinator.Committed += value; }
            remove { CommitCoordinator.Committed -= value; }
        }
        // 根据提交的端点编号判断手持装备是否需要同步，避免为筛选通知创建显示快照。
        public bool AffectsEquippedWeapon(LoadoutCommitRecord commit)
        {
            if (commit.SelectedWeaponChanged || !commit.DetailsComplete || commit.Before.Epoch != commit.After.Epoch
                || commit.RuntimeItemsChanged && commit.Changes.Count == 0) return true;
            foreach (var slot in WeaponFallbackOrder)
            {
                string endpoint = GetRoleSlot(slot)?.Id;
                foreach (LoadoutEndpointChange change in commit.Changes)
                    if (change.EndpointId == endpoint) return true;
            }
            return false;
        }

        public bool IsPublishingCommit => CommitCoordinator.IsPublishing;

        internal LoadoutOperationKey CreateOperationKey(LoadoutOperationChannel channel, int requestId = 0,
            string session = null)
        {
            return new LoadoutOperationKey(ActorId, CommitCoordinator.Epoch, session ?? CommitCoordinator.Epoch, channel, requestId);
        }

        internal LoadoutStateVersion CaptureStateVersion(LootSource source = null) => CommitCoordinator.Capture(source);

        private void PublishRuntimeTransaction(LoadoutCommitRecord commit, Action publishEndpoints)
        {
            CommitCoordinator.Queue(commit, publishEndpoints);
            CommitCoordinator.Flush();
        }

        // 枚举参与该次转移的角色槽位、储物区和战利品分区。
        internal IEnumerable<IRoleDisplayEndpoint> TransferEndpoints(LootSource external)
        {
            foreach (RoleSlotConfiguration slot in slots)
            {
                yield return endpoints[slot.slotId];
                if (slot.slotId.HasStorage()) yield return slot.containerController;
            }
            if (external == null) yield break;
            foreach (LootSection part in external.Sections)
            {
                yield return part.GridEndpoint;
                if (part.BodyEndpoint != null) yield return part.BodyEndpoint;
            }
        }

        // 在同一事务内验证意图、写入并排队。调用方保存去重回执后再发布变化。
        internal LoadoutFailure CommitTransfer(ILoadoutEndpoint from, ILoadoutEndpoint to, LoadoutDropIntent intent,
            LoadoutOperationKey key, LoadoutStateVersion before, LootSource external,
            out LoadoutCommitRecord commit)
        {
            commit = null;
            if (!IsAuthority || !isActiveAndEnabled)
                return new LoadoutFailure(LoadoutResultCode.AccessDenied, "角色库存当前不可修改。");
            if (!CanAccessEndpoint(from, external) || !CanAccessEndpoint(to, external))
                return new LoadoutFailure(LoadoutResultCode.AccessDenied, "来源或目标不属于本次库存操作。");
            if (!CommitCoordinator.TryEnter(out IDisposable transaction, out LoadoutFailure failure)) return failure;
            using (transaction)
            {
                if (!PreparedLoadoutOperation.TryPrepareDetailed(from, to, intent, out var operation, out failure)) return failure;
                operation.TrackDependencies(TransferEndpoints(external));
                if (!CommitCoordinator.TryCommit(operation, key, before, external, out commit, out failure)) return failure;
                CommitCoordinator.Queue(commit, () => operation.PublishChanges(external));
            }
            return default;
        }

        // 限定本次提交可写的角色端点和已打开的拾取来源。
        private bool CanAccessEndpoint(ILoadoutEndpoint endpoint, LootSource source) => endpoint != null
            && (OwnsEndpoint(endpoint) || source != null && source.IsActive && source.Owns(endpoint));
    }
}
