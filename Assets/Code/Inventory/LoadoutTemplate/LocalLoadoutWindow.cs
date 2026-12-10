using System;
using System.Collections.Generic;
using RPG4.Backpack.Core;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 持有本地窗口路由、拾取交互和显示缓存，按会话分派物品操作。
    public sealed class LocalLoadoutWindow : IDisposable
    {
        private readonly RoleLoadoutController role;
        private readonly object route;
        private bool disposed;
        private EventSubscription windowIntent, stateQuery, dropIntent;
        private LoadoutWindowSession windowSession;
        private LocalLoadoutReceipts receipts;
        private LocalLootSession lootSession;
        private LootSource lootSource;
        private bool inventoryDirty, lootDirty;
        private readonly Dictionary<object, (string id, int revision, int contents, bool ready)> displayed = new();
        public bool IsWindowOpen => windowSession != null;
        public event Action WindowOpened;

        // 绑定窗口将要访问的角色库存和本机视图地址。
        public LocalLoadoutWindow(RoleLoadoutController role, object route)
        {
            this.role = role;
            this.route = route;
        }

        // 从本机路由接收窗口意图，并在角色库存停用时同步关闭会话。
        public void Connect()
        {
            if (disposed || windowIntent.IsAlive) return;
            role.Unavailable += Close;
            windowIntent = EventBus.Global.Subscribe<bool>(LoadoutChannels.WindowRequested, route, this, SetWindowOpen);
            stateQuery = EventBus.Global.Subscribe(LoadoutChannels.WindowStateRequested, route, this, SendFullState);
            SendFullState();
        }

        // 关闭当前窗口并撤销角色级订阅。
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            role.Unavailable -= Close;
            windowIntent.Dispose();
            stateQuery.Dispose();
            Close();
        }

        // 库存停用或本地入口退出时同步终止未完成的交互。
        private void Close()
        {
            if (IsWindowOpen) SetWindowOpen(false);
        }

        // 创建或终止本地窗口会话，并发布当前显示状态。
        private void SetWindowOpen(bool open)
        {
            if (open && (disposed || !role || !role.isActiveAndEnabled)) return;
            if (open && windowSession == null)
            {
                if (!role.EnsureInitialized(out string error)) { Debug.LogWarning(error, role); return; }
                BeginWindow();
            }
            if (!open) EndWindow();
            SendFullState();
        }

        // 先建立提交入口再通知输入方，返回本次身份用于识别同步关窗或重新开窗。
        private LoadoutWindowSession BeginWindow()
        {
            var opened = new LoadoutWindowSession();
            windowSession = opened;
            receipts = new LocalLoadoutReceipts();
            dropIntent = EventBus.Global.Subscribe<LoadoutOperationRequest>(LoadoutChannels.OperationRequested,
                windowSession, this, SubmitDrop);
            role.Changed += MarkInventoryDirty;
            role.RulesChanged += MarkRulesDirty;
            WindowOpened?.Invoke();
            return opened;
        }

        // 先使旧会话失效，再断开拾取和库存变化来源。
        private void EndWindow()
        {
            dropIntent.Dispose();
            windowSession?.Close();
            windowSession = null;
            receipts = null;
            role.Changed -= MarkInventoryDirty;
            role.RulesChanged -= MarkRulesDirty;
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
            if (disposed) { error = "本地背包已停用。"; return false; }
            if (!LocalLootSession.CanOpen(source, role, actor, anchor, distance, out error)) return false;
            EndWindow();
            var opened = BeginWindow();
            if (!ReferenceEquals(windowSession, opened))
            {
                error = "拾取窗口已关闭。";
                return false;
            }
            if (!LocalLootSession.TryOpen(source, role, actor, anchor, distance, opened, out lootSession, out error))
            {
                SetWindowOpen(false);
                return false;
            }
            lootSource = source;
            lootSource.Changed += MarkLootDirty;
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
        public void Refresh()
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
                foreach (RoleSlotConfiguration slot in role.Configuration)
                {
                    ContainerSnapshot body = ChangedSnapshot(role.GetRoleSlot(slot.slotId), full);
                    ContainerSnapshot grid = ChangedSnapshot(slot.slotId.HasStorage() ? slot.containerController : null, full);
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
                EventBus.Global.Publish(LoadoutChannels.WindowChanged, route,
                    new LoadoutWindowState(windowSession, changes, lootSource != null, sections));
        }

        // 先按显示版本筛选端点，仅为首次展示或发生变化的槽位复制内容。
        private ContainerSnapshot ChangedSnapshot(IRoleDisplayEndpoint endpoint, bool full)
        {
            if (endpoint == null) return null;
            var stamp = endpoint.DisplayVersion;
            if (!full && displayed.TryGetValue(endpoint.EventSource, out var previous) && previous == stamp)
                return null;
            ContainerSnapshot snapshot = endpoint.Snapshot;
            displayed[endpoint.EventSource] = stamp;
            return snapshot;
        }

        // 只分派一次操作，事务负责版本复核、去重及失败回滚。
        private void SubmitDrop(LoadoutOperationRequest request)
        {
            if (windowSession == null || !ReferenceEquals(request.Session, windowSession)) return;
            ILoadoutEndpoint from = null, to = null;
            foreach (ILoadoutEndpoint endpoint in role.TransferEndpoints(lootSource))
            {
                if (ReferenceEquals(endpoint.EventSource, request.Source)) from = endpoint;
                if (ReferenceEquals(endpoint.EventSource, request.Target)) to = endpoint;
            }
            bool usesLoot = from is IExternalLootEndpoint || to is IExternalLootEndpoint;
            LootSource external = usesLoot ? lootSource : null;
            var channel = usesLoot ? LoadoutOperationChannel.Loot : LoadoutOperationChannel.Local;
            var key = role.CreateOperationKey(channel, request.RequestId, windowSession.Id);
            var before = role.CaptureStateVersion(external);
            var log = receipts;
            bool cached = log.TryReplay(request, key, before, out LoadoutOperationOutcome outcome, external?.Id);
            PreparedLoadoutOperation operation = null;
            LoadoutCommitRecord commit = null;
            if (!cached)
            {
                LoadoutFailure failure = external != null && !lootSession.IsAccessible
                    ? new LoadoutFailure(LoadoutResultCode.SessionExpired, "战利品会话已失效。")
                    : role.CommitTransfer(from, to, request.Intent, key, before, external, out operation, out commit);
                outcome = new LoadoutOperationOutcome(key, commit == null ? failure.Code : LoadoutResultCode.Success,
                    failure.Reason, commit, role.CaptureStateVersion(external));
                log.Store(request, outcome, external?.Id);
            }
            try
            {
                EventBus.Global.Publish(LoadoutChannels.OperationCompleted, request.Session, new LoadoutOperationResult(request, outcome));
            }
            finally
            {
                if (commit != null) operation.PublishChanges(external, role, commit);
            }
            if (!ReferenceEquals(windowSession, request.Session)) return;
            if (!outcome.Success) SendFullState();
            else PublishWindow(false);
        }
    }
}
