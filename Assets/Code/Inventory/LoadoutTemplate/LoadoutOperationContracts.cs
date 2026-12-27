using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public enum LoadoutResultCode
    {
        Unknown = 0, Success = 1, InvalidRequest = 2, SessionExpired = 3,
        ConfigurationMismatch = 4, AccessDenied = 5, RevisionConflict = 6,
        ItemUnavailable = 7, ItemReserved = 8, CapacityExceeded = 9, RuleRejected = 10,
        DuplicateRequestConflict = 11, RequestExpired = 12, SnapshotInvalid = 13,
        NotReady = 14, Timeout = 15, InternalError = 16
    }

    public readonly struct LoadoutFailure
    {
        public LoadoutFailure(LoadoutResultCode code, string reason)
        { Code = code; Reason = reason ?? string.Empty; }
        public LoadoutResultCode Code { get; }
        public string Reason { get; }
    }

    // 以预览时确认的两端、位置、方向和版本提交，重发必须保留完整意图。
    public readonly struct LoadoutDropIntent
    {
        public LoadoutDropIntent(int requestId, string sourceContainerId,
            string targetContainerId, string itemId, string targetItemId, Vector2Int sourceOrigin,
            Vector2Int origin, Vector2Int targetItemOrigin, int sourceVersion, int targetVersion, bool? rotated = null)
        {
            RequestId = requestId; SourceContainerId = sourceContainerId; TargetContainerId = targetContainerId;
            ItemId = itemId; TargetItemId = targetItemId; SourceOrigin = sourceOrigin; Origin = origin;
            Rotated = rotated; TargetItemOrigin = targetItemOrigin; SourceVersion = sourceVersion; TargetVersion = targetVersion;
        }
        public int RequestId { get; }
        public string SourceContainerId { get; }
        public string TargetContainerId { get; }
        public string ItemId { get; }
        public string TargetItemId { get; }
        public Vector2Int SourceOrigin { get; }
        public Vector2Int Origin { get; }
        public Vector2Int TargetItemOrigin { get; }
        public int SourceVersion { get; }
        public int TargetVersion { get; }
        public bool? Rotated { get; }
        public bool IsSwap => !string.IsNullOrEmpty(TargetItemId);
    }

    // 按请求号交付存取回执或本机超时提示，实际库存和来源变化独立更新。
    public readonly struct LoadoutOperationResult
    {
        public readonly int RequestId;
        public readonly LoadoutResultCode Code;
        public readonly string Reason;
        public bool Success => Code == LoadoutResultCode.Success;

        public LoadoutOperationResult(int requestId, LoadoutResultCode code, string reason)
        {
            RequestId = requestId;
            Code = code;
            Reason = reason ?? string.Empty;
        }
    }
}
