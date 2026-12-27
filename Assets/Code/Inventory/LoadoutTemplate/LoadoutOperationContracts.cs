using System;
using System.Collections.Generic;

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

    public enum LoadoutOperationChannel { Inventory, Loot, Runtime, Local, System, FirearmShot }

    internal readonly struct LoadoutStateVersion
    {
        public LoadoutStateVersion(string epoch, long roleRevision, string sourceId, int sourceRevision)
        {
            Epoch = epoch ?? string.Empty; RoleRevision = roleRevision;
            SourceId = sourceId ?? string.Empty; SourceRevision = sourceRevision;
        }
        public string Epoch { get; }
        public long RoleRevision { get; }
        public string SourceId { get; }
        public int SourceRevision { get; }
    }

    internal readonly struct LoadoutEndpointChange
    {
        public LoadoutEndpointChange(string endpointId, int beforeRevision, int afterRevision)
        {
            EndpointId = endpointId ?? string.Empty; BeforeRevision = beforeRevision; AfterRevision = afterRevision;
        }
        public string EndpointId { get; }
        public int BeforeRevision { get; }
        public int AfterRevision { get; }
    }

    public sealed class LoadoutCommitRecord
    {
        // 提交完成后候选列表不再修改。只对外公开只读视图，省去每次提交重复复制。
        internal LoadoutCommitRecord(LoadoutOperationChannel channel,
            IReadOnlyList<LoadoutEndpointChange> changes, bool runtimeItemsChanged = false, bool selectedWeaponChanged = false,
            bool detailsComplete = true)
        {
            Channel = channel;
            Changes = changes ?? Array.Empty<LoadoutEndpointChange>();
            RuntimeItemsChanged = runtimeItemsChanged; SelectedWeaponChanged = selectedWeaponChanged;
            DetailsComplete = detailsComplete;
        }

        // 只有原位扣弹才不需要重绑武器。同编号的全量副本也会替换物品引用。
        internal static LoadoutCommitRecord Shot(LoadoutEndpointChange change) =>
            new LoadoutCommitRecord(LoadoutOperationChannel.FirearmShot, new[] { change }, runtimeItemsChanged: true)
                { IsShotDelta = true };

        public bool IsShotDelta { get; private set; }
        internal LoadoutOperationChannel Channel { get; }
        internal IReadOnlyList<LoadoutEndpointChange> Changes { get; }
        internal bool RuntimeItemsChanged { get; }
        internal bool SelectedWeaponChanged { get; }
        /// <summary>为 false 时 Changes 是提交摘要，完整状态由同批权威快照提供。</summary>
        internal bool DetailsComplete { get; }
    }

    public sealed class LoadoutOperationOutcome
    {
        internal LoadoutOperationOutcome(LoadoutResultCode code, string message)
        { Code = code; Message = message ?? string.Empty; }
        public LoadoutResultCode Code { get; }
        public string Message { get; }
        public bool Success => Code == LoadoutResultCode.Success;
    }
}
