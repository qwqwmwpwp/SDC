using System;
using System.Collections.Generic;
using SDC.Events;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 持有本地窗口路由、拾取交互和显示缓存，按会话分派物品操作。
    public sealed class LocalLoadoutWindow : IDisposable
    {
        private readonly RoleLoadoutController role;
        private readonly object route;
        private EventSubscription windowIntent, stateQuery, dropIntent;
        private bool disposed;
        private LoadoutWindowSession windowSession;
        private readonly ILoadoutConnection connection;
        private LoadoutTransferSession standalone;
        private LocalLootSession lootSession;
        private LootSource lootSource;
        private bool inventoryDirty, lootDirty;
        private readonly Dictionary<object, (string id, int revision, int contents, bool ready)> displayed = new();
        public bool IsWindowOpen => windowSession != null;
        public event Action WindowOpened;

        // 绑定窗口将要访问的角色库存和本机视图地址。
        public LocalLoadoutWindow(RoleLoadoutController role, object route, ILoadoutConnection connection = null)
        {
            this.role = role;
            this.route = route ?? throw new ArgumentNullException(nameof(route));
            this.connection = connection;
        }

        // 从本机路由接收窗口意图，并在角色库存停用时同步关闭会话。
        public void Connect()
        {
            if (disposed || windowIntent.IsAlive) return;
            var bus = EventBus.Global;
            windowIntent = bus.SubscribeExclusive<bool>(LoadoutChannels.WindowRequested, route, this, SetWindowOpen);
            stateQuery = bus.Subscribe(LoadoutChannels.WindowStateRequested, route, this, SendFullState);
            role.Unavailable += Close;
            SendFullState();
        }

        // 关闭当前窗口并撤销角色级订阅。
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            windowIntent.Dispose();
            stateQuery.Dispose();
            role.Unavailable -= Close;
            Close();
        }

        // 库存停用或本地入口退出时同步终止未完成的交互。
        private void Close() => SetWindowOpen(false);

        // 创建或终止本地窗口会话，并发布当前显示状态。
        private void SetWindowOpen(bool open)
        {
            if (open == IsWindowOpen) return;
            if (open)
            {
                if (disposed || !role || !role.isActiveAndEnabled || connection?.CanOpen == false) return;
                if (!role.EnsureInitialized(out string error)) { Debug.LogWarning(error, role); return; }
                if (BeginWindow() == null) return;
            }
            else EndWindow();
            SendFullState();
        }

        // 输入方和连接都可能同步关窗或重新开窗，只交还仍有效的本次会话。
        private LoadoutWindowSession BeginWindow()
        {
            var opened = new LoadoutWindowSession();
            windowSession = opened;
            if (connection == null) standalone = new LoadoutTransferSession(role, opened.Id);
            dropIntent = EventBus.Global.SubscribeExclusive<LoadoutDropIntent>(LoadoutChannels.OperationRequested,
                opened, this, intent => SubmitDrop(opened, intent));
            role.Changed += MarkInventoryDirty;
            role.RulesChanged += MarkRulesDirty;
            WindowOpened?.Invoke();
            if (opened.IsActive) connection?.Open(this, opened.Id);
            return opened.IsActive ? opened : null;
        }

        // 先使旧会话失效，再断开拾取和库存变化来源。
        private void EndWindow()
        {
            var closing = windowSession;
            if (closing == null) return;
            closing.Close();
            windowSession = null;
            dropIntent.Dispose();
            standalone = null;
            role.Changed -= MarkInventoryDirty;
            role.RulesChanged -= MarkRulesDirty;
            BindSource(null);
            lootSession?.Dispose();
            lootSession = null;
            displayed.Clear();
            inventoryDirty = lootDirty = false;
            connection?.Close(closing.Id);
        }

        // 整备页持有本地仓库，无需场景中的拾取点。对局连接不能通过这里绕开距离检查。
        public void OpenWarehouse(LootSource page)
        {
            if (disposed || connection != null || page == null || !page.IsActive) return;
            if (lootSession != null) EndWindow();
            bool first = windowSession == null;
            if (first && BeginWindow() == null) return;
            BindSource(page);
            PublishWindow(first); // 翻页沿用个人装备与容器，仅更新仓库和待刷新的端点。
        }

        // 绑定新的拾取源，旧来源的请求不得进入新会话。
        public bool OpenLoot(LootSource source, Transform actor, Transform anchor, float distance, out string error)
        {
            if (disposed) { error = "本地背包已停用。"; return false; }
            if (connection != null) { error = "对局内的拾取来源由主机按距离分配。"; return false; }
            if (!LocalLootSession.CanOpen(source, role, actor, anchor, distance, out error)) return false;
            EndWindow();
            var opened = BeginWindow();
            if (opened == null)
            {
                error = "拾取窗口已关闭。";
                return false;
            }
            if (!LocalLootSession.TryOpen(source, role, actor, anchor, distance, opened, out lootSession, out error))
            {
                SetWindowOpen(false);
                return false;
            }
            BindSource(source);
            SendFullState();
            if (opened.IsActive) return true;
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
            bool refreshLoot = full || lootDirty;
            if (lootSource != null && refreshLoot)
            {
                sections = new List<LootSectionSnapshot>();
                foreach (LootSection part in lootSource.Sections)
                    sections.Add(new LootSectionSnapshot(part.Kind, part.Grid.Snapshot, part.Body?.Snapshot));
            }
            inventoryDirty = lootDirty = false;
            if (refreshLoot || changes != null)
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

        // 网络拾取和背包共用窗口。旧会话的迟到更新不能重新打开已经关闭的窗口。
        public void SetGround(string session, LootSource source)
        {
            if (windowSession != null && windowSession.Id == session) BindSource(source);
        }

        // 仓库翻页、切换拾取来源和关窗共用同一处订阅交接。
        private void BindSource(LootSource source)
        {
            if (ReferenceEquals(lootSource, source)) return;
            if (lootSource != null) lootSource.Changed -= MarkLootDirty;
            lootSource = source;
            if (source != null) source.Changed += MarkLootDirty;
            // 等同批个人库存、地面和回执都到达再投影，避免中间帧显示同一物品两份。
            lootDirty = true;
        }

        public void Close(string session)
        {
            if (windowSession != null && windowSession.Id == session) Close();
        }

        // 对局通过连接提交给主机，整备和独立背包使用本地事务。
        private void SubmitDrop(LoadoutWindowSession session, LoadoutDropIntent intent)
        {
            if (!ReferenceEquals(windowSession, session)) return;
            if (connection != null)
            {
                connection.Submit(session.Id, intent);
                return;
            }
            if (lootSession != null && !lootSession.IsAccessible)
            {
                Complete(session.Id, intent.RequestId, LoadoutResultCode.SessionExpired, "战利品会话已失效。");
                return;
            }
            var outcome = standalone.Submit(intent, lootSource);
            Complete(session.Id, intent.RequestId, outcome.Code, outcome.Message);
        }

        // 回调可能同步关窗或切换来源，只有原会话仍在时才补发投影。
        public void Complete(string session, int id, LoadoutResultCode code, string message)
        {
            var current = windowSession;
            if (current == null || current.Id != session) return;
            EventBus.Global.Publish(LoadoutChannels.OperationCompleted, current,
                new LoadoutOperationResult(id, code, message));
            if (current.IsActive) PublishWindow(code != LoadoutResultCode.Success);
        }
    }
}
