using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    // 每次开窗独立去重。请求只标识两端的实例号，主机从当前角色和允许访问的来源重新查找端点。
    public sealed class LoadoutTransferSession
    {
        private readonly RoleInventory role;
        public string Session { get; }
        private readonly LocalLoadoutReceipts receipts = new();

        public LoadoutTransferSession(RoleInventory role, string session)
        {
            this.role = role;
            Session = session;
        }

        public LoadoutOperationResult Submit(LoadoutDropIntent intent, LootSource source)
        {
            // 一次操作可能取空遗物并自动切页。先查原会话回执，只有新请求按当前可访问来源解析。
            if (!role.IsActive || !role.IsAuthority)
                return new LoadoutOperationResult(intent.RequestId, LoadoutResultCode.AccessDenied, "角色库存当前不可修改。");
            if (receipts.ReplayOrBegin(intent) is { } replay) return replay;

            var failure = role.CommitTransfer(intent, source, out var commit);
            // 成功与拒绝都先记入原会话，通知中的重发只能读回本次结果。
            var result = receipts.Store(intent, commit == null ? failure.Code : LoadoutResultCode.Success, failure.Reason);
            if (commit != null) role.CommitCoordinator.Flush();
            return result;
        }
    }

    // 每次开窗独立保留最近的回执。淘汰记录后仍拒绝旧编号。
    internal sealed class LocalLoadoutReceipts
    {
        private const int Capacity = 128;
        private readonly Dictionary<int, (LoadoutDropIntent Intent, LoadoutOperationResult Result)> receipts = new();
        private readonly Queue<int> order = new();
        private int highestRequest;

        // 同号必须逐字段匹配原意图。新请求先占用编号，返回空值让会话继续提交。
        internal LoadoutOperationResult? ReplayOrBegin(LoadoutDropIntent request)
        {
            int id = request.RequestId;
            if (receipts.TryGetValue(id, out var receipt))
                return receipt.Intent.Equals(request) ? receipt.Result
                    : new LoadoutOperationResult(id, LoadoutResultCode.DuplicateRequestConflict, "重复请求编号对应不同操作。");
            if (id <= 0)
                return new LoadoutOperationResult(id, LoadoutResultCode.InvalidRequest, "操作编号无效。");
            if (id <= highestRequest)
                return new LoadoutOperationResult(id, LoadoutResultCode.RequestExpired, "旧操作回执已过期，请重新操作。");
            highestRequest = id;
            return null;
        }

        // 由原意图确定编号，缓存与返回给调用方的回执保持一致。
        internal LoadoutOperationResult Store(LoadoutDropIntent request, LoadoutResultCode code, string reason)
        {
            var result = new LoadoutOperationResult(request.RequestId, code, reason);
            if (receipts.Count == Capacity) receipts.Remove(order.Dequeue());
            receipts.Add(result.RequestId, (request, result));
            order.Enqueue(result.RequestId);
            return result;
        }
    }
}
