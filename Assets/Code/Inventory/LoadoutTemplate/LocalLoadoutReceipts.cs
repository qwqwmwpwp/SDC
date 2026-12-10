using System;
using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    /// <summary>每次打开窗口创建独立的回执表，阻止同一操作重复提交。</summary>
    internal sealed class LocalLoadoutReceipts
    {
        private readonly struct Receipt
        {
            internal Receipt(LoadoutOperationRequest request, LoadoutOperationOutcome outcome, string contextId)
            {
                Source = request.Source; Target = request.Target;
                Intent = request.Intent; Outcome = outcome; ContextId = contextId;
            }
            private object Source { get; }
            private object Target { get; }
            private LoadoutDropIntent Intent { get; }
            private string ContextId { get; }
            internal LoadoutOperationOutcome Outcome { get; }
            internal bool Matches(LoadoutOperationRequest request, LoadoutOperationKey key, string contextId) =>
                ReferenceEquals(Source, request.Source) && ReferenceEquals(Target, request.Target)
                && Intent.Equals(request.Intent)
                && Outcome.Key.Equals(key) && string.Equals(ContextId, contextId, StringComparison.Ordinal);
        }

        private const int Capacity = 128;
        private readonly Dictionary<int, Receipt> receipts = new Dictionary<int, Receipt>();
        private readonly Queue<int> order = new Queue<int>();
        private int highestRequest;

        // 返回 true 表示已有回执或应拒绝。只有新编号会推进最高编号并进入执行。
        internal bool TryReplay(LoadoutOperationRequest request, LoadoutOperationKey key, LoadoutStateVersion current,
            out LoadoutOperationOutcome outcome, out bool replayed, string contextId = null)
        {
            outcome = null;
            replayed = false;
            if (receipts.TryGetValue(request.RequestId, out Receipt receipt))
            {
                replayed = receipt.Matches(request, key, contextId);
                outcome = replayed
                    ? new LoadoutOperationOutcome(key, receipt.Outcome.Code, receipt.Outcome.Message, receipt.Outcome.Commit, current)
                    : new LoadoutOperationOutcome(key, LoadoutResultCode.DuplicateRequestConflict,
                        "重复请求编号对应不同操作。", null, current);
                return true;
            }
            if (request.RequestId <= 0)
            {
                outcome = new LoadoutOperationOutcome(key, LoadoutResultCode.InvalidRequest, "操作编号无效。", null, current);
                return true;
            }
            if (request.RequestId <= highestRequest)
            {
                outcome = new LoadoutOperationOutcome(key, LoadoutResultCode.RequestExpired,
                    "旧操作回执已过期，请重新操作。", null, current);
                return true;
            }
            highestRequest = request.RequestId;
            return false;
        }

        internal void Store(LoadoutOperationRequest request, LoadoutOperationOutcome outcome, string contextId = null)
        {
            if (receipts.Count == Capacity) receipts.Remove(order.Dequeue());
            receipts.Add(request.RequestId, new Receipt(request, outcome, contextId));
            order.Enqueue(request.RequestId);
        }
    }
}
