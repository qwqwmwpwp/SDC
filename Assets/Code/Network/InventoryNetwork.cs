using Mirror;
using RPG4.LoadoutTemplate;

// 只负责消息分发，库存会话随对局角色建立和释放。
internal static class InventoryNetwork
{
    internal static void RegisterServer()
    {
        NetworkServer.ReplaceHandler<InventorySelectRequest>(Select);
        NetworkServer.ReplaceHandler<InventoryRefreshRequest>((peer, request) =>
        {
            if (Owned(peer, request.Actor, out var entry)) entry.SendTo(peer);
        });
        NetworkServer.ReplaceHandler<InventoryWindowRequest>((peer, request) =>
        {
            if (!Owned(peer, request.Actor, out var entry) || !ValidId(request.Session)) return;
            if (request.Open) entry.AcceptOpen(request.Session);
            else entry.AcceptClose(request.Session);
        });
        NetworkServer.ReplaceHandler<InventoryTransferRequest>((peer, request) =>
        {
            if (!Owned(peer, request.Actor, out var entry) || !ValidId(request.Session)) return;
            if (!ValidId(request.Source) || !ValidId(request.Target) || !ValidId(request.Item)
                || request.TargetItem?.Length > 160 || request.Request <= 0) return;
            entry.Transfer(request.Session, request.Intent);
        });
    }

    private static bool ValidId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 160;

    private static bool Owned(NetworkConnectionToClient peer, uint id, out InventorySession entry)
    {
        var player = MatchSession.OwnedBy(peer);
        entry = player && player.NetId == id ? player.Inventory : null;
        return entry != null && entry.Role && entry.Role.IsAuthority;
    }

    private static void Select(NetworkConnectionToClient peer, InventorySelectRequest request)
    {
        if (!Owned(peer, request.Actor, out var entry)) return;
        var player = entry.Player;
        if (!player.CanUseWeapon || request.Control != player.ControlVersion || entry.IsOpen
            || !request.Slot.Layout().IsWeapon || !entry.Role.TrySelectWeapon(request.Slot, out _))
            entry.SendTo(peer);
    }

    internal static void RegisterClient()
    {
        NetworkClient.ReplaceHandler<InventoryStateMessage>(message =>
        {
            var actor = MatchSession.Find(message.Actor);
            if (MatchSession.IsServer || !actor || message.State.Public == actor.IsLocal) return;
            var entry = actor.Inventory;
            if (!entry.Role.ApplyReplica(message.State)) entry.Refresh();
        });
        NetworkClient.ReplaceHandler<InventoryShotMessage>(message =>
        {
            if (Local(message.Actor, out var entry) && !entry.Role.ApplyShot(message.Shot)) entry.Refresh();
        });
        NetworkClient.ReplaceHandler<InventoryGroundMessage>(message =>
        {
            if (Local(message.Actor, out var entry)) entry.ReceiveGround(message);
        });
        NetworkClient.ReplaceHandler<InventoryReceipt>(message =>
        {
            if (Local(message.Actor, out var entry)) entry.ReceiveReceipt(message);
        });
    }

    private static bool Local(uint id, out InventorySession entry)
    {
        var player = MatchSession.Local;
        entry = !MatchSession.IsServer && player && player.NetId == id ? player.Inventory : null;
        return entry != null;
    }
}
