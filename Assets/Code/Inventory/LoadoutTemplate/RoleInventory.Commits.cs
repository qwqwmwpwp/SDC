using System;
using RPG4.Backpack.Items;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 维护本角色的库存版本、操作提交和有序发布。
    public sealed partial class RoleInventory
    {
        private LoadoutCommitCoordinator commitCoordinator;
        internal LoadoutCommitCoordinator CommitCoordinator => commitCoordinator
            ?? (commitCoordinator = new LoadoutCommitCoordinator(this));

        internal LoadoutStateVersion CaptureStateVersion(LootSource source = null) => CommitCoordinator.Capture(source);

        // 按回退后的实际手持记录槽位和实物，改选空槽不一定会切枪。
        internal (InventoryEntry item, LoadoutSlotId slot) CaptureHand()
        {
            var item = CurrentWeaponEntry(out var slot);
            return item == null ? default : (item, slot);
        }

        // 换工作副本需要本地重绑。装配未变的上膛等操作不需要向旁观者重发外观。
        internal LoadoutCommitRecord DescribeCommit((InventoryEntry item, LoadoutSlotId slot) previous, int slots, int bodies)
        {
            var current = CaptureHand();
            bool equipped = previous != current;
            bool appearance = equipped && (previous.slot != current.slot || !ReferenceEquals(previous.item?.Definition, current.item?.Definition) ||
                !ItemAssemblyTraversal.SameStructure(previous.item?.RuntimeItem, current.item?.RuntimeItem));
            foreach (var id in Worn)
                if ((bodies & LoadoutCommitRecord.Bit(id)) != 0) { appearance = true; break; }
            return new LoadoutCommitRecord(slots, equipped, appearance);
        }

        // 外部来源通知结束后，窗口只需合并受影响的槽。
        internal void PublishRuntimeChanged(LoadoutCommitRecord commit)
        {
            if (Changed == null) return;
            foreach (Action<LoadoutCommitRecord> listener in Changed.GetInvocationList())
                try { listener(commit); } catch (Exception error) { Debug.LogException(error); }
        }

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

                var before = CaptureStateVersion(source);
                var operation = new PreparedLoadoutOperation();
                if (!operation.TryMove(from, to, intent, out failure)) return failure;
                if (!CommitCoordinator.TryCommit(operation, before, source, out commit, out failure)) return failure;
                // 当前请求的回执先交由会话保存，外部通知可能立即触发翻页。
                CommitCoordinator.Queue(commit, source == null ? null : source.Publish);
                return default;
            }
        }
    }
}
