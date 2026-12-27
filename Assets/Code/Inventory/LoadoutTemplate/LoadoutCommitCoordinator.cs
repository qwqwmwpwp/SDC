using System;
using System.Collections.Generic;
using SDC.Events;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    /// <summary>角色权威版本、事务互斥、提交事实和顺序发布的唯一拥有者。</summary>
    internal sealed class LoadoutCommitCoordinator
    {
        private readonly RoleInventory role;
        private readonly Queue<(LoadoutCommitRecord commit, Action publish)> publications
            = new Queue<(LoadoutCommitRecord, Action)>();
        private bool executing;
        private bool publishing;

        internal LoadoutCommitCoordinator(RoleInventory role)
        {
            this.role = role;
            Epoch = Guid.NewGuid().ToString("N");
        }

        internal string Epoch { get; }
        internal long Revision { get; private set; }
        internal bool IsExecuting => executing;
        internal bool IsPublishing => publishing || publications.Count != 0;
        private bool CanAdvance => Revision < long.MaxValue;

        // 地面与角色分开持有版本，同一笔转移一起复核。
        internal LoadoutStateVersion Capture(LootSource source = null) =>
            new LoadoutStateVersion(Epoch, Revision, source?.Id, source?.Revision ?? 0);

        private void AdvanceVersion()
        {
            if (!CanAdvance) throw new InvalidOperationException("角色库存版本已达到上限。");
            Revision++;
        }

        internal bool TryEnter(out IDisposable transaction, out LoadoutFailure failure)
        {
            transaction = null;
            if (executing)
                return Fail(LoadoutResultCode.NotReady, "角色库存正在完成另一笔操作。", out failure);
            if (!CanAdvance)
                return Fail(LoadoutResultCode.RevisionConflict, "角色库存版本已达到上限。", out failure);
            executing = true;
            transaction = new Transaction(this);
            failure = default;
            return true;
        }

        internal bool ValidateVersion(LoadoutStateVersion expected, out LoadoutFailure failure)
        {
            if (expected.RoleRevision != Revision
                || !string.Equals(expected.Epoch, Epoch, StringComparison.Ordinal))
                return Fail(LoadoutResultCode.RevisionConflict, "角色库存版本已改变。", out failure);
            failure = default;
            return true;
        }

        // 在现有事务内一次写入手持槽差量并排队，发布时仍使用统一的提交顺序。
        internal bool TryCommitShot(PreparedFirearmShot shot, LoadoutSlotEndpoint current,
            LoadoutStateVersion before, out LoadoutFailure failure)
        {
            using var sample = LoadoutProfiler.Commit.Auto();
            if (!executing || !CanAdvance)
                return Fail(LoadoutResultCode.NotReady, "库存当前不能提交射击。", out failure);
            if (!ValidateVersion(before, out failure)) return false;
            if (!shot.Matches(current))
                return Fail(LoadoutResultCode.RevisionConflict, "手持武器或弹药已改变。", out failure);

            shot.Apply();
            AdvanceVersion();
            Queue(LoadoutCommitRecord.Shot(current.SlotId), null);
            return true;
        }

        // 校验参与者的版本，写入本地变更并生成对应的提交记录。
        internal bool TryCommit(PreparedLoadoutOperation prepared,
            LoadoutStateVersion before, LootSource source, out LoadoutCommitRecord commit,
            out LoadoutFailure failure, Action completeModel = null)
        {
            commit = null;
            if (!executing)
                return Fail(LoadoutResultCode.NotReady, "库存提交未持有事务。", out failure);
            if (!ValidateVersion(before, out failure)) return false;
            if (source != null)
            {
                if (!string.Equals(source.Id, before.SourceId, StringComparison.Ordinal) || source.Revision != before.SourceRevision)
                    return Fail(LoadoutResultCode.RevisionConflict, "战利品库存版本已改变。", out failure);
                if (source.Revision > int.MaxValue - prepared.CountWrites(source))
                    return Fail(LoadoutResultCode.RevisionConflict, "战利品库存版本已达到上限。", out failure);
            }
            var hand = role.CaptureHand();
            if (!prepared.TryCommit(out int slots, out int bodies, out failure)) return false;
            completeModel?.Invoke();
            AdvanceVersion();
            commit = role.DescribeCommit(hand, slots, bodies);
            return true;
        }

        internal void Queue(LoadoutCommitRecord commit, Action publish)
        {
            if (commit == null) throw new ArgumentNullException(nameof(commit));
            publications.Enqueue((commit, publish));
        }

        internal void Flush()
        {
            if (publishing) return;
            publishing = true;
            try
            {
                while (publications.Count != 0)
                {
                    var next = publications.Dequeue();
                    // 每笔先推送提交记录，再刷新外部来源与角色窗口。回调引发的新事务按顺序处理。
                    EventBus.Global.Publish(LoadoutChannels.Committed, role, next.commit);
                    if (next.publish != null) Notify(next.publish);
                    role.PublishRuntimeChanged(next.commit);
                }
            }
            finally { publishing = false; }
        }

        private static void Notify(Action action)
        {
            try { action(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        private static bool Fail(LoadoutResultCode code, string reason, out LoadoutFailure failure)
        { failure = new LoadoutFailure(code, reason); return false; }

        private sealed class Transaction : IDisposable
        {
            private LoadoutCommitCoordinator owner;
            internal Transaction(LoadoutCommitCoordinator owner) => this.owner = owner;
            public void Dispose()
            {
                if (owner == null) return;
                owner.executing = false;
                owner = null;
            }
        }
    }
}
