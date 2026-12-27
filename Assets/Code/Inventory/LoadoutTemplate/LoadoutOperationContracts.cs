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

    // 同一次写入只报告受影响的角色槽、手持和穿戴。外部来源有自己的版本。
    public sealed class LoadoutCommitRecord
    {
        internal int AffectedSlots { get; }
        public bool AffectsEquippedWeapon { get; }
        public bool AffectsAppearance { get; }
        public bool IsShotDelta { get; private set; }

        internal LoadoutCommitRecord(int slots, bool equipped, bool appearance)
        {
            AffectedSlots = slots;
            AffectsEquippedWeapon = equipped;
            AffectsAppearance = appearance;
        }

        // 与副本校验共用十槽编号。全量副本替换物品引用，即使同编号也要重新绑定。
        internal static int Bit(LoadoutSlotId id) => 1 << (int)id;
        public bool AffectsSlot(LoadoutSlotId id) => (AffectedSlots & Bit(id)) != 0;
        internal static readonly LoadoutCommitRecord Full = new(-1, true, true);

        // 仅原位扣弹走专用差量。
        internal static LoadoutCommitRecord Shot(LoadoutSlotId id) =>
            new LoadoutCommitRecord(Bit(id), false, false) { IsShotDelta = true };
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
