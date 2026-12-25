using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    /// <summary>每次打开窗口创建独立的回执表，阻止同一操作重复提交。</summary>
    internal sealed class LocalLoadoutReceipts
    {
        private const int Capacity = 128;
        private readonly Dictionary<int, (LoadoutDropIntent Intent, LoadoutOperationOutcome Outcome)> receipts = new();
        private readonly Queue<int> order = new Queue<int>();
        private int highestRequest;

        // 整包拾取或交换成功后原本体槽已经注销，重发仍须用原操作的来源校验回执。
        internal bool WasLoot(int requestId) => receipts.TryGetValue(requestId, out var receipt)
            && receipt.Outcome.Key.Channel == LoadoutOperationChannel.Loot;

        // 返回 true 表示已有回执或应拒绝。只有新编号会推进最高编号并进入执行。
        internal bool TryReplay(LoadoutDropIntent request, LoadoutOperationKey key, LoadoutStateVersion current,
            out LoadoutOperationOutcome outcome)
        {
            outcome = null;
            if (receipts.TryGetValue(request.RequestId, out var receipt))
            {
                var original = receipt.Outcome;
                outcome = original.Key.Equals(key) && original.Current.SourceId == current.SourceId && receipt.Intent.Equals(request)
                    ? new LoadoutOperationOutcome(key, original.Code, original.Message, original.Commit, current)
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

        internal void Store(LoadoutDropIntent request, LoadoutOperationOutcome outcome)
        {
            if (receipts.Count == Capacity) receipts.Remove(order.Dequeue());
            receipts.Add(request.RequestId, (request, outcome));
            order.Enqueue(request.RequestId);
        }
    }
}
