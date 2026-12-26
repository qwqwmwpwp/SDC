using System;
using Mirror;
using RPG4.LoadoutTemplate;
using SDC.Events;

// 主机转发已提交的变化，客机把本地窗口意图发往主机。战场持有并释放权威库存。
internal sealed class InventorySession : ILoadoutConnection, IWeaponSelection, IDisposable
{
    private readonly PlayerSync sync;
    private readonly EventSubscription inventoryChanges;
    private LocalLoadoutWindow window;
    private string clientWindow;
    private bool disposed, refreshing;
    private ulong lastSelection;
    private LoadoutSlotId requestedSlot;
    private long? confirmedRevision = -1;
    private Player Actor => sync.Actor;
    private bool CanSend => !disposed && Actor.IsLocal && sync.Session.CanPlay && NetworkClient.isConnected;

    internal readonly BattleInventory Authority;
    internal readonly RoleLoadoutController Role;
    internal bool IsOpen => Authority?.IsOpen ?? clientWindow != null;
    public bool CanOpen => CanSend && BattleInventory.CanAccess(Actor, Role);
    // 最新申请未收到回执，或本地库存落后于回执版本时，保留所申请的槽位。
    public LoadoutSlotId? PendingSelection =>
        !disposed && (!confirmedRevision.HasValue || Role.Revision < confirmedRevision.Value) ? requestedSlot : null;

    // 权威库存、个人副本和旁观副本只绑定其中一种。
    internal InventorySession(PlayerSync sync, BattleInventory authority)
    {
        this.sync = sync;
        Authority = authority;
        if (authority != null)
        {
            Role = authority.Role;
            inventoryChanges = EventBus.Global.Subscribe<LoadoutCommitRecord>(
                LoadoutChannels.Committed, Role, this, OnCommit);
            if (!Actor.IsLocal && !Actor.IsBot)
            {
                authority.GroundChanged += SendGround;
                Role.RulesChanged += authority.PublishGround;
            }
            return;
        }

        Role = BattleInventory.RequireRole(Actor);
        if (Actor.IsLocal)
        {
            Role.BindReplica(Actor.ActorId, LoadoutAudience.Owner, this);
            if (Actor.TryGetComponent(out LocalRoleBackpack backpack)) backpack.Bind(Role, this);
        }
        else Role.BindReplica(Actor.ActorId, LoadoutAudience.Observer);
    }

    // 重连时原角色仍由主机控制，席位已验证的接收者可先取得自己的库存。
    internal void SendTo(NetworkConnectionToClient recipient)
    {
        if (disposed || recipient == null || Authority == null || !Role) return;
        var audience = recipient == sync.Session.Server.Recipient(sync) ? LoadoutAudience.Owner : LoadoutAudience.Observer;
        recipient.Send(new InventoryStateMessage { Actor = Actor.ActorId, State = Role.CaptureReplica(audience) });
    }

    // 私有弹药差量先于战斗确认发送。单发不改变外观，其余操作按需构造一次公共快照。
    private void OnCommit(LoadoutCommitRecord commit)
    {
        if (disposed || !Actor) return;
        uint id = Actor.ActorId;
        var recipient = sync.Session.Server.Recipient(sync);
        if (commit.Key.Channel == LoadoutOperationChannel.FirearmShot)
        {
            recipient?.Send(new InventoryShotMessage { Actor = id, Shot = Role.CaptureShot() });
            return;
        }
        recipient?.Send(new InventoryStateMessage
        {
            Actor = id, State = Role.CaptureReplica(LoadoutAudience.Owner, commit)
        });
        if (!Role.AffectsAppearance(commit) || !sync.Session.Server.Interest.HasRecipient(id, recipient)) return;
        sync.Session.Server.Interest.Send(id, new InventoryStateMessage
        {
            Actor = id, State = Role.CaptureReplica(LoadoutAudience.Observer)
        }, recipient);
    }

    // 本人首次全量同步成功后再交接操作权。补发期间的多个缺版差量只申请一次刷新。
    internal void ReceiveState(in LoadoutReplica state)
    {
        if (disposed || state.Public == Actor.IsLocal) return;
        bool full = !state.Public && state.Full;
        bool initial = full && !Role.EnsureInitialized(out _);
        if (!Role.ApplyReplica(state)) { Refresh(); return; }
        if (!full) return;
        refreshing = false;
        if (initial) sync.Session.InventoryReady(Actor);
        if (confirmedRevision > Role.Revision) Refresh();
    }

    // 合并缺版请求，入场确认之前也允许补取本人库存。
    internal void Refresh()
    {
        if (disposed || refreshing || !Actor.IsLocal || Authority != null || !NetworkClient.isConnected) return;
        refreshing = true;
        NetworkClient.Send(new InventoryRefreshRequest { Actor = Actor.ActorId });
    }

    // 主机按连接消费递增选槽号。重复或迟到的请求只校正库存，不会再切回旧槽。
    internal bool Select(in InventorySelectRequest request)
    {
        if (request.Request <= lastSelection) return false;
        lastSelection = request.Request;
        return request.Control == sync.ControlVersion && Authority.TrySelectWeapon(request.Slot);
    }

    // 每个请求都有自己的编号。改选覆盖待决意愿，旧回执不能解除新申请的限制。
    public bool RequestSelection(LoadoutSlotId slot)
    {
        if (!CanSend || IsOpen || !Actor.CanUseWeapon) return false;
        requestedSlot = slot;
        confirmedRevision = null;
        NetworkClient.Send(new InventorySelectRequest
        {
            Actor = Actor.ActorId, Control = sync.ControlVersion, Slot = slot, Request = ++lastSelection
        });
        return true;
    }

    // 只确认最后一次选择，库存缺版则继续等待。
    internal void ConfirmSelection(in InventorySelectionResult result)
    {
        if (disposed || result.Request != lastSelection || confirmedRevision.HasValue) return;
        confirmedRevision = result.Revision;
        if (PendingSelection.HasValue) Refresh();
    }

    // 只有客机本人的窗口通过这条连接收发意图和回执。
    public void Open(LocalLoadoutWindow localWindow, string session)
    {
        window = localWindow;
        clientWindow = session;
        NetworkClient.Send(new InventoryWindowRequest { Actor = Actor.ActorId, Session = session, Open = true });
    }

    // 关闭当前窗口时使用原有会话标识。
    public void Close(string session)
    {
        if (clientWindow != session) return;
        window = null;
        clientWindow = null;
        if (!disposed && NetworkClient.isConnected)
            NetworkClient.Send(new InventoryWindowRequest { Actor = Actor.ActorId, Session = session });
    }

    // 仅已放行成员可发出当前窗口的移动请求。
    public void Submit(string session, LoadoutDropIntent intent)
    {
        if (CanSend && session == clientWindow)
            NetworkClient.Send(new InventoryTransferRequest(Actor.ActorId, session, intent));
    }

    public void CycleLoot(string session, string source, bool forward)
    {
        if (CanSend && session == clientWindow)
            NetworkClient.Send(new InventoryCycleRequest
            {
                Actor = Actor.ActorId, Session = session, Source = source, Forward = forward
            });
    }

    // 原操作者离线后，新连接从自己的首个请求重新计数。
    internal void OwnerLeft()
    {
        lastSelection = 0;
        Authority.CloseWindow();
    }

    // 断线和主机拒绝时都先撤销会话，防止窗口回调重复发包。
    private void CloseWindow()
    {
        var closing = window;
        string session = clientWindow;
        window = null;
        clientWindow = null;
        closing?.Close(session);
    }

    // 失败时先重新同步两端来源，再按原会话和请求号发送结果。
    internal void Transfer(string session, LoadoutDropIntent intent)
    {
        var result = Authority.Transfer(session, intent);
        if (result == null) return;
        if (!result.Success)
        {
            SendTo(sync.Owner);
            Authority.PublishGround();
        }
        sync.Owner?.Send(new InventoryReceipt
        {
            Actor = Actor.ActorId, Session = session, Request = intent.RequestId,
            Code = result.Code, Reason = result.Message
        });
    }

    // 只向当前操作者公开附近地面物品。
    private void SendGround(string session, LootSource source, LootPage page)
    {
        sync.Owner?.Send(new InventoryGroundMessage
        {
            Actor = Actor.ActorId, Session = session, Closed = source == null,
            Ground = source == null ? default : GroundLootValue.Capture(source), Page = page,
            Reserved = source == null ? null : Role.CaptureReservations()
        });
    }

    // 过期窗口的地面更新不能替换新窗口。
    internal void ReceiveGround(InventoryGroundMessage message)
    {
        if (clientWindow != message.Session || window == null) return;
        if (message.Closed) CloseWindow();
        else window.SetGround(clientWindow, Role.RestoreGround(message.Ground), message.Page, message.Reserved);
    }

    // 交给窗口按请求编号完成操作。
    internal void ReceiveReceipt(InventoryReceipt receipt) =>
        window?.Complete(receipt.Session, receipt.Request, receipt.Code, receipt.Reason);

    // 解除库存订阅并关闭仍处于等待状态的窗口。
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        inventoryChanges.Dispose();
        if (Authority != null)
        {
            Authority.GroundChanged -= SendGround;
            Role.RulesChanged -= Authority.PublishGround;
        }
        else CloseWindow();
    }
}
