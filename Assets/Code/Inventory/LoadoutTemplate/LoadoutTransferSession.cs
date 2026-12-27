namespace RPG4.LoadoutTemplate
{
    // 每次开窗独立去重。请求只标识两端的实例号，主机从当前角色和允许访问的来源重新查找端点。
    public sealed class LoadoutTransferSession
    {
        private readonly RoleInventory role;
        public string Session { get; }
        private readonly LocalLoadoutReceipts receipts = new LocalLoadoutReceipts();

        public LoadoutTransferSession(RoleInventory role, string session)
        {
            this.role = role;
            Session = session;
        }

        public LoadoutOperationOutcome Submit(LoadoutDropIntent intent, LootSource source)
        {
            // 一次操作可能取空遗物并自动切页。先查原会话回执，只有新请求按当前可访问来源解析。
            if (!role.IsActive || !role.IsAuthority)
                return new LoadoutOperationOutcome(LoadoutResultCode.AccessDenied, "角色库存当前不可修改。");
            if (receipts.TryReplay(intent, out var replay)) return replay;

            var failure = role.CommitTransfer(intent, source, out var commit);
            var outcome = new LoadoutOperationOutcome(commit == null ? failure.Code : LoadoutResultCode.Success, failure.Reason);
            receipts.Store(intent, outcome);
            if (commit != null) role.CommitCoordinator.Flush();
            return outcome;
        }
    }
}
