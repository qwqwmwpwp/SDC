namespace RPG4.LoadoutTemplate
{
    // 每次开窗独立去重。请求只标识两端的实例号，主机从当前角色和允许访问的来源重新查找端点。
    public sealed class LoadoutTransferSession
    {
        private readonly RoleLoadoutController role;
        private readonly string session;
        private readonly LocalLoadoutReceipts receipts = new LocalLoadoutReceipts();

        public LoadoutTransferSession(RoleLoadoutController role, string session)
        {
            this.role = role;
            this.session = session;
        }

        public LoadoutOperationOutcome Submit(LoadoutDropIntent intent, LootSource source)
        {
            ILoadoutEndpoint from = null, to = null;
            foreach (var endpoint in role.TransferEndpoints(source))
            {
                string id = endpoint.DisplayVersion.id;
                if (id == intent.SourceContainerId) from = endpoint;
                if (id == intent.TargetContainerId) to = endpoint;
            }
            bool usesLoot = from is LootEndpoint || to is LootEndpoint;
            var external = usesLoot ? source : null;
            var channel = usesLoot ? LoadoutOperationChannel.Loot : LoadoutOperationChannel.Inventory;
            var key = role.CreateOperationKey(channel, intent.RequestId, session);
            var before = role.CaptureStateVersion(external);
            var request = new LoadoutOperationRequest(from?.EventSource, to?.EventSource, intent);
            if (receipts.TryReplay(request, key, before, out var replay, external?.Id)) return replay;

            var failure = role.CommitTransfer(from, to, intent, key, before, external, out var commit);
            var outcome = new LoadoutOperationOutcome(key, commit == null ? failure.Code : LoadoutResultCode.Success,
                failure.Reason, commit, role.CaptureStateVersion(external));
            receipts.Store(request, outcome, external?.Id);
            if (commit != null) role.CommitCoordinator.Flush();
            return outcome;
        }
    }
}
