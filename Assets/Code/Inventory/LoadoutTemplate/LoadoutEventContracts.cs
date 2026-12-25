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
}
