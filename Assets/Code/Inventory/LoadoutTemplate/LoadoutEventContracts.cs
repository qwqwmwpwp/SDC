namespace RPG4.LoadoutTemplate
{
    // 界面只接收此次操作的结论。实际物品、容器与版本由窗口状态单独更新。
    public readonly struct LoadoutOperationResult
    {
        public readonly int RequestId;
        public readonly LoadoutResultCode Code;
        public readonly string Reason;

        internal LoadoutOperationResult(int requestId, LoadoutResultCode code, string reason)
        {
            RequestId = requestId;
            Code = code;
            Reason = reason ?? string.Empty;
        }
    }

    // 主机按本次会话查出的真实端点与原始意图共同标识一次提交。
    internal readonly struct LoadoutOperationRequest
    {
        internal LoadoutOperationRequest(object source, object target, LoadoutDropIntent intent)
        {
            Source = source;
            Target = target;
            Intent = intent;
        }

        internal readonly object Source, Target;
        internal readonly LoadoutDropIntent Intent;
        internal int RequestId => Intent.RequestId;
    }
}
