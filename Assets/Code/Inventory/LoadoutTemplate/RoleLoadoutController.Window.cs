using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 角色端管理本地背包会话、读取投影和物品操作的唯一入口。
    public sealed partial class RoleLoadoutController
    {
        private object localRoute;
        private object WindowRoute => localRoute ?? string.Intern(ownerKey);
        private EventSubscription windowIntent, stateQuery, dropIntent;
        private LoadoutWindowSession windowSession;
        private LocalLoadoutReceipts receipts;
        private LocalLootSession lootSession;
        private LootSource lootSource;
        private bool inventoryDirty, lootDirty;
        private readonly Dictionary<object, (string id, int revision, int contents, bool ready)> displayed = new();
        public bool IsWindowOpen => windowSession != null;
        public event Action WindowOpened;

        // 初始化时指定本地玩家唯一的事件地址。
        public void BindLocalOwner(GameObject route)
        {
            if (ReferenceEquals(localRoute, route)) return;
            UnbindWindowEvents();
            localRoute = route;
            if (initialized && isActiveAndEnabled) BindWindowEvents();
        }

        // 只在角色的路由上接收窗口意图与完整状态查询。
        private void BindWindowEvents()
        {
            windowIntent.Dispose();
            stateQuery.Dispose();
            windowIntent = EventBus.Global.Subscribe<bool>(LoadoutChannels.WindowRequested, WindowRoute, this, SetWindowOpen);
            stateQuery = EventBus.Global.Subscribe(LoadoutChannels.WindowStateRequested, WindowRoute, this, SendFullState);
            SendFullState();
        }

        // 关闭当前窗口并撤销角色级订阅。
        private void UnbindWindowEvents()
        {
            windowIntent.Dispose();
            stateQuery.Dispose();
            if (windowSession != null) SetWindowOpen(false);
        }

        // 创建或终止角色侧会话，同步发布权威开关状态。
        public void SetWindowOpen(bool open)
        {
            if (open && !isActiveAndEnabled) return;
            if (open && windowSession == null)
            {
                if (!EnsureInitialized(out string error)) { Debug.LogWarning(error, this); return; }
                BeginWindow();
            }
            if (!open) EndWindow();
            SendFullState();
        }

        // 在发布窗口显示前占用角色输入并订阅唯一提交入口。
        private void BeginWindow()
        {
            windowSession = new LoadoutWindowSession();
            receipts = new LocalLoadoutReceipts();
            dropIntent = EventBus.Global.Subscribe<LoadoutOperationRequest>(LoadoutChannels.OperationRequested,
                windowSession, this, SubmitDrop);
            Changed += MarkInventoryDirty;
            WindowOpened?.Invoke();
        }

        // 先使旧会话失效，再断开拾取和库存变化来源。
        private void EndWindow()
        {
            dropIntent.Dispose();
            windowSession?.Close();
            windowSession = null;
            receipts = null;
            Changed -= MarkInventoryDirty;
            if (lootSource != null) lootSource.Changed -= MarkLootDirty;
            lootSession?.Dispose();
            lootSession = null;
            lootSource = null;
            displayed.Clear();
            inventoryDirty = lootDirty = false;
        }

        // 绑定新的拾取源，旧来源的请求不得进入新会话。
        public bool OpenLoot(LootSource source, Transform actor, Transform anchor, float distance, out string error)
        {
            if (!LocalLootSession.CanOpen(source, this, actor, anchor, distance, out error)) return false;
            EndWindow();
            BeginWindow();
            if (!LocalLootSession.TryOpen(source, this, actor, anchor, distance, windowSession, out lootSession, out error))
            {
                SetWindowOpen(false);
                return false;
            }
            lootSource = source;
            lootSource.Changed += MarkLootDirty;
            var opened = windowSession;
            SendFullState();
            if (ReferenceEquals(windowSession, opened)) return true;
            error = "拾取窗口已关闭。";
            return false;
        }

        // 合并同一事务通知的多个容器刷新请求。
        private void MarkInventoryDirty() => inventoryDirty = true;

        // 物品预占只影响规则，不一定推进容器位置版本。
        private void MarkRulesDirty()
        {
            if (windowSession == null) return;
            displayed.Clear();
            inventoryDirty = true;
        }

        // 标记外部物资分区需要重新投影。
        private void MarkLootDirty() => lootDirty = true;

        // 越界时退出拾取并保留个人背包，帧末推送已完成的库存变化。
        private void LateUpdate()
        {
            if (windowSession == null) return;
            if (lootSession != null && !lootSession.IsAccessible)
            {
                EndWindow();
                SetWindowOpen(true);
                return;
            }
            if (inventoryDirty || lootDirty) PublishWindow(false);
        }

        // 为初次开窗、重新订阅和过期操作提供完整状态。
        private void SendFullState() => PublishWindow(true);

        // 仅为变化的槽或储物区构造显示投影，关闭时发布空会话。
        private void PublishWindow(bool full)
        {
            List<LoadoutRoleBinding> changes = null;
            List<LootSectionSnapshot> sections = null;
            if (windowSession != null && (full || inventoryDirty))
            {
                foreach (RoleSlotConfiguration slot in slots)
                {
                    ContainerSnapshot body = ChangedSnapshot(endpoints[slot.slotId], full);
                    ContainerSnapshot grid = ChangedSnapshot((int)slot.slotId < 4 ? slot.containerController : null, full);
                    if (body == null && grid == null) continue;
                    changes ??= new List<LoadoutRoleBinding>();
                    changes.Add(new LoadoutRoleBinding(slot.slotId, body, grid));
                }
            }
            if (lootSource != null && (full || lootDirty))
            {
                sections = new List<LootSectionSnapshot>();
                foreach (LootSection part in lootSource.Sections)
                    sections.Add(new LootSectionSnapshot(part.Kind, part.Grid.Snapshot, part.Body?.Snapshot));
            }
            inventoryDirty = lootDirty = false;
            if (full || changes != null || sections != null)
                EventBus.Global.Publish(LoadoutChannels.WindowChanged, WindowRoute,
                    new LoadoutWindowState(windowSession, changes, lootSource != null, sections));
        }

        // 按端点身份、储物编号、版本与可用性筛选发生变化的显示。
        private ContainerSnapshot ChangedSnapshot(ILoadoutEndpoint endpoint, bool full)
        {
            if (endpoint == null) return null;
            ContainerSnapshot state = endpoint.Snapshot;
            int contents = (endpoint as LoadoutSlotEndpoint)?.Item?.Storage?.Revision ?? 0;
            var stamp = (state.Id, state.Revision, contents, state.IsReady);
            if (!full && displayed.TryGetValue(endpoint.EventSource, out var previous) && previous == stamp) return null;
            displayed[endpoint.EventSource] = stamp;
            return state;
        }

        // 枚举本会话允许提交的角色槽位、储物区和战利品分区。
        private IEnumerable<ILoadoutEndpoint> WindowEndpoints(LootSource external)
        {
            foreach (RoleSlotConfiguration slot in slots)
            {
                yield return endpoints[slot.slotId];
                if ((int)slot.slotId < 4) yield return slot.containerController;
            }
            if (external == null) yield break;
            foreach (LootSection part in external.Sections)
            {
                yield return part.Grid;
                if (part.Body != null) yield return part.Body;
            }
        }

        // 只分派一次操作，事务负责版本复核、去重及失败回滚。
        private void SubmitDrop(LoadoutOperationRequest request)
        {
            if (windowSession == null || !ReferenceEquals(request.Session, windowSession)) return;
            ILoadoutEndpoint from = null, to = null;
            foreach (ILoadoutEndpoint endpoint in WindowEndpoints(lootSource))
            {
                if (ReferenceEquals(endpoint.EventSource, request.Source)) from = endpoint;
                if (ReferenceEquals(endpoint.EventSource, request.Target)) to = endpoint;
            }
            bool usesLoot = from is IExternalLootEndpoint || to is IExternalLootEndpoint;
            LootSource external = usesLoot ? lootSource : null;
            var channel = usesLoot ? LoadoutOperationChannel.Loot : LoadoutOperationChannel.Local;
            var key = CreateOperationKey(channel, request.RequestId, windowSession.Id);
            var before = CaptureStateVersion(external);
            var log = receipts;
            bool cached = log.TryReplay(request, key, before, out LoadoutOperationOutcome outcome, out bool replayed, external?.Id);
            PreparedLoadoutOperation operation = null;
            LoadoutCommitRecord commit = null;
            if (!cached)
            {
                LoadoutFailure failure = PrepareDrop(from, to, request, key, before, external, out operation, out commit);
                outcome = new LoadoutOperationOutcome(key, commit == null ? failure.Code : LoadoutResultCode.Success,
                    failure.Reason, commit, CaptureStateVersion(external));
                log.Store(request, outcome, external?.Id);
            }
            LoadoutDiagnostics.RecordOutcome(outcome, replayed);
            try
            {
                EventBus.Global.Publish(LoadoutChannels.OperationCompleted, request.Session, new LoadoutOperationResult(request, outcome));
            }
            finally
            {
                if (commit != null) operation.PublishChanges(external, this, commit);
            }
            if (!ReferenceEquals(windowSession, request.Session)) return;
            if (!outcome.Success) SendFullState();
            else PublishWindow(false);
        }

        // 在同一事务内验证本次意图和依赖，先统一写入并排队，再由调用方发布回执与变更。
        private LoadoutFailure PrepareDrop(ILoadoutEndpoint from, ILoadoutEndpoint to, LoadoutOperationRequest request,
            LoadoutOperationKey key, LoadoutStateVersion before, LootSource external,
            out PreparedLoadoutOperation operation, out LoadoutCommitRecord commit)
        {
            operation = null;
            commit = null;
            if (from == null || to == null) return new LoadoutFailure(LoadoutResultCode.AccessDenied, "来源或目标已失效。");
            if (external != null && !lootSession.IsAccessible)
                return new LoadoutFailure(LoadoutResultCode.SessionExpired, "战利品会话已失效。");
            if (!CommitCoordinator.TryEnter(out IDisposable transaction, out LoadoutFailure failure)) return failure;
            using (transaction)
            {
                if (!PreparedLoadoutOperation.TryPrepareDetailed(from, to, request.Intent, out operation, out failure)) return failure;
                operation.TrackDependencies(WindowEndpoints(external));
                if (!CommitCoordinator.TryCommit(operation, key, before, external, out commit, out failure)) return failure;
                operation.StageChanges(external, this, commit);
            }
            return default;
        }
    }
}
