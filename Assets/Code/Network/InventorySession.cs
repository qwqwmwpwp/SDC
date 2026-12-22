using System;
using Mirror;
using RPG4.LoadoutTemplate;
using SDC.Events;
using UnityEngine;

// 一个对局角色的库存同步和窗口会话。远端主机只保存会话身份，不创建该玩家的 UI。
internal sealed class InventorySession : ILoadoutConnection, IDisposable
{
    internal readonly Player Player;
    internal readonly RoleLoadoutController Role;
    private readonly float range;
    private string active;
    private LocalLoadoutWindow window;
    private InventoryGround ground;
    private Vector3 lastSearchPosition;
    private const float SearchStep = .25f;
    private LoadoutTransferSession transfers;
    private bool disposed;
    private readonly EventSubscription inventoryChanges;
    internal bool IsOpen => active != null;
    public bool CanOpen => !disposed && Player && Player.isActiveAndEnabled && !Player.IsDead &&
        Role && Role.isActiveAndEnabled && Role.EnsureInitialized(out _);

    internal InventorySession(Player player, LoadoutKit kit)
    {
        Player = player;
        var equipment = player.GetComponent<CharacterEquipment>();
        if (!equipment || !equipment.Role) throw new InvalidOperationException("对局角色缺少装备或库存。");
        Role = equipment.Role;
        var backpack = player.GetComponent<LocalRoleBackpack>();
        range = backpack ? backpack.InteractionDistance : 3f;
        if (MatchSession.IsServer)
        {
            if (!Role.InitializeAuthority(player.NetId, out string error, kit)) throw new InvalidOperationException(error);
            if (MatchSession.IsOnline) inventoryChanges = EventBus.Global.Subscribe<LoadoutCommitRecord>(
                LoadoutChannels.Committed, Role, this, OnCommit);
        }
        else Role.BindReplica(player.NetId, player.IsLocal ? RequestSelection : null);
    }

    // 只有拥有者能获取个人库存，其余接收者仅同步穿戴与手持外观。
    internal void SendTo(NetworkConnectionToClient recipient)
    {
        if (disposed || recipient == null || !Role || !Role.IsAuthority) return;
        recipient.Send(new InventoryStateMessage
        {
            Actor = Player.NetId, State = Role.CaptureReplica(recipient != Player.Owner)
        });
    }

    // 成功射击的私有差量必须先于战斗确认抵达。单发不改变外观，不向其他玩家发送弹药。
    private void OnCommit(LoadoutCommitRecord commit)
    {
        if (disposed || !Player || !MatchSession.IsOnline || !Role.IsAuthority) return;
        uint id = Player.NetId;
        if (commit.Key.Channel == LoadoutOperationChannel.FirearmShot)
        {
            Player.Owner?.Send(new InventoryShotMessage { Actor = id, Shot = Role.CaptureShot() });
            return;
        }
        Player.Owner?.Send(new InventoryStateMessage { Actor = id, State = Role.CaptureReplica(false, commit) });
        if (!Role.AffectsAppearance(commit)) return;
        InventoryStateMessage visible = default;
        foreach (var peer in NetworkServer.connections.Values)
        {
            if (!peer.isReady || peer == Player.Owner) continue;
            if (visible.Actor == 0)
                visible = new InventoryStateMessage { Actor = id, State = Role.CaptureReplica(true) };
            peer.Send(visible);
        }
    }

    internal void Refresh()
    {
        if (!disposed && Player.IsLocal && !Role.IsAuthority)
            NetworkClient.Send(new InventoryRefreshRequest { Actor = Player.NetId });
    }

    private void RequestSelection(LoadoutSlotId slot)
    {
        if (disposed || IsOpen || !Player.CanUseWeapon) return;
        NetworkClient.Send(new InventorySelectRequest
        {
            Actor = Player.NetId, Control = Player.ControlVersion, Slot = slot
        });
    }

    public void Open(LocalLoadoutWindow localWindow, string session)
    {
        window = localWindow;
        if (Role.IsAuthority) AcceptOpen(session);
        else
        {
            active = session;
            NetworkClient.Send(new InventoryWindowRequest { Actor = Player.NetId, Session = session, Open = true });
        }
    }

    public void Close(string session)
    {
        window = null;
        if (active != session || disposed) return;
        if (!Role.IsAuthority && NetworkClient.isConnected)
            NetworkClient.Send(new InventoryWindowRequest { Actor = Player.NetId, Session = session });
        AcceptClose(session);
    }

    // 同一窗口的所有转移沿用同一张回执表，重复开窗包不得清掉已经完成的请求。
    internal void AcceptOpen(string session)
    {
        if (active != session)
        {
            if (IsOpen) AcceptClose(active);
            active = session;
            transfers = new LoadoutTransferSession(Role, session);
        }
        if (!CanOpen) { DenyWindow(); return; }
        if (ground == null) BindGround();
        else SendGround();
    }

    internal void AcceptClose(string session)
    {
        if (active != session) return;
        CloseWindow();
    }

    // 连接丢失时没有关窗请求。释放地面物品的访问权，保留角色库存和后续提交订阅。
    internal void CloseWindow()
    {
        active = null;
        transfers = null;
        ReleaseGround();
    }

    private void DenyWindow()
    {
        string session = active;
        AcceptClose(session);
        if (Player.IsLocal) window?.Close(session);
        else Player.Owner?.Send(new InventoryGroundMessage { Actor = Player.NetId, Session = session, Closed = true });
    }

    public void Submit(string session, LoadoutDropIntent intent)
    {
        if (session != active || disposed) return;
        if (Role.IsAuthority) Transfer(session, intent);
        else NetworkClient.Send(new InventoryTransferRequest(Player.NetId, session, intent));
    }

    // 所有写入都走同一份预检和事务。访问距离在提交时重新计算，不信任客户端的目标和坐标。
    internal void Transfer(string session, LoadoutDropIntent intent)
    {
        if (session != active || transfers == null) return;
        CheckAccess();
        if (session != active) return;
        var result = transfers.Submit(intent, ground.Source);
        var receipt = new InventoryReceipt
        {
            Actor = Player.NetId, Session = session, Request = intent.RequestId,
            Code = result.Code, Reason = result.Message
        };
        if (Player.IsLocal) ReceiveReceipt(receipt);
        else
        {
            if (!result.Success)
            {
                SendTo(Player.Owner);
                SendGround();
            }
            Player.Owner?.Send(receipt);
        }
    }

    internal void ReceiveReceipt(InventoryReceipt receipt) =>
        window?.Complete(receipt.Session, receipt.Request, receipt.Code, receipt.Reason);

    // 两个来源范围可能重叠。每移动四分之一米重选最近格，越界时立即复核。
    internal void CheckAccess()
    {
        if (!CanOpen) { DenyWindow(); return; }
        if (ground == null || !ground.InReach(Player, range)
            || (Player.InteractionPosition - lastSearchPosition).sqrMagnitude >= SearchStep * SearchStep)
            BindGround();
    }

    private void BindGround()
    {
        lastSearchPosition = Player.InteractionPosition;
        var nearest = InventoryGround.Acquire(Player, range, ground);
        if (nearest == ground) return;
        ReleaseGround();
        ground = nearest;
        if (Player.IsLocal) window?.SetGround(active, ground.Source);
        else
        {
            ground.Source.Changed += SendGround;
            SendGround();
        }
    }

    private void ReleaseGround()
    {
        if (ground == null) return;
        ground.Source.Changed -= SendGround;
        ground.Release();
        ground = null;
    }

    private void SendGround()
    {
        if (ground == null || !CanOpen || !ground.InReach(Player, range)) return;
        if (Player.IsLocal) window?.SetGround(active, ground.Source);
        else Player.Owner?.Send(new InventoryGroundMessage
        {
            Actor = Player.NetId, Session = active, Ground = GroundLootValue.Capture(ground.Source)
        });
    }

    internal void ReceiveGround(InventoryGroundMessage message)
    {
        if (active != message.Session || window == null) return;
        if (message.Closed)
        {
            active = null;
            window.Close(message.Session);
        }
        else window.SetGround(active, Role.RestoreGround(message.Ground));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        inventoryChanges.Dispose();
        if (IsOpen) window?.Close(active);
        window = null;
        CloseWindow();
    }
}
