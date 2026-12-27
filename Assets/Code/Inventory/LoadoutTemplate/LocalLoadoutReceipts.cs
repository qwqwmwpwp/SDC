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

        // 表的生命周期等于一次开窗，同号必须逐字段匹配原意图（含两端编号、位置和版本）。
        internal bool TryReplay(LoadoutDropIntent request, out LoadoutOperationOutcome outcome)
        {
            if (receipts.TryGetValue(request.RequestId, out var receipt))
                outcome = receipt.Intent.Equals(request) ? receipt.Outcome
                    : new LoadoutOperationOutcome(LoadoutResultCode.DuplicateRequestConflict, "重复请求编号对应不同操作。");
            else if (request.RequestId <= 0)
                outcome = new LoadoutOperationOutcome(LoadoutResultCode.InvalidRequest, "操作编号无效。");
            else if (request.RequestId <= highestRequest)
                outcome = new LoadoutOperationOutcome(LoadoutResultCode.RequestExpired, "旧操作回执已过期，请重新操作。");
            else
            {
                highestRequest = request.RequestId;
                outcome = null;
                return false;
            }
            return true;
        }

        internal void Store(LoadoutDropIntent request, LoadoutOperationOutcome outcome)
        {
            if (receipts.Count == Capacity) receipts.Remove(order.Dequeue());
            receipts.Add(request.RequestId, (request, outcome));
            order.Enqueue(request.RequestId);
        }
    }
}
