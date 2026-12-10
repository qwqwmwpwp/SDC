namespace RPG4.LoadoutTemplate
{
    /// <summary>只携带本次来源与目标的操作请求，不携带角色全部容器的索引。</summary>
    public readonly struct LoadoutOperationRequest
    {
        // 封装一次拖放的会话、操作编号与两端地址。
        public LoadoutOperationRequest(LoadoutWindowSession session, int requestId,
            object source, object target, LoadoutDropIntent intent)
        {
            Session = session; RequestId = requestId;
            Source = source; Target = target; Intent = intent;
        }
        public LoadoutWindowSession Session { get; }
        public int RequestId { get; }
        public object Source { get; }
        public object Target { get; }
        public LoadoutDropIntent Intent { get; }
    }

    // 角色事务的最终结果，只返回请求者所在会话。
    public readonly struct LoadoutOperationResult
    {
        // 关联已处理请求与库存事务结果。
        public LoadoutOperationResult(LoadoutOperationRequest request, LoadoutOperationOutcome outcome)
        {
            Session = request.Session; RequestId = request.RequestId;
            Outcome = outcome;
            Success = outcome != null && outcome.Success;
            Reason = outcome?.Message ?? string.Empty;
        }
        public LoadoutWindowSession Session { get; }
        public int RequestId { get; }
        public bool Success { get; }
        public string Reason { get; }
        public LoadoutOperationOutcome Outcome { get; }
        public LoadoutResultCode Code => Outcome?.Code ?? (Success ? LoadoutResultCode.Success : LoadoutResultCode.Unknown);
    }
}
