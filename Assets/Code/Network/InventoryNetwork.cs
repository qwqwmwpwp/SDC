using Mirror;

// 仅在联机时注册收发入口。连接归属由本局会话核对，物品事务交给对应角色的战斗库存。
internal static class InventoryNetwork
{
    internal static void RegisterServer(MatchRoom room)
    {
        NetworkServer.ReplaceHandler<InventorySelectRequest>((peer, request) =>
        {
            var owner = room.OwnedBy(peer, request.Actor);
            // 角色临时停用时同一席位仍可收到拒绝和纠正，但不能提交选槽。
            var entry = (owner ?? room.Syncing(peer, request.Actor))?.Inventory;
            if (entry == null) return;
            if (owner == null || !entry.Select(request))
                entry.SendTo(peer);

            // 改选时提交事件已同步发送库存差量。同槽不产生提交，也需要沿可靠通道确认。
            peer.Send(new InventorySelectionResult
            {
                Actor = request.Actor, Request = request.Request, Revision = entry.Role.Revision
            });
        });
        // 接管之前只允许本人补取私有快照，选槽和移动物品仍需先完成进场。
        NetworkServer.ReplaceHandler<InventoryRefreshRequest>((peer, request) =>
            room.Syncing(peer, request.Actor)?.Inventory.SendTo(peer));
        NetworkServer.ReplaceHandler<InventoryWindowRequest>((peer, request) =>
        {
            var inventory = Window(peer, request.Actor, request.Session)?.Authority;
            if (inventory == null) return;
            if (request.Open) inventory.Open(null, request.Session);
            else inventory.Close(request.Session);
        });
        NetworkServer.ReplaceHandler<InventoryCycleRequest>((peer, request) =>
        {
            if (!ValidId(request.Source)) return;
            Window(peer, request.Actor, request.Session)?.Authority.CycleLoot(
                request.Session, request.Source, request.Forward);
        });
        NetworkServer.ReplaceHandler<InventoryTransferRequest>((peer, request) =>
        {
            var entry = Window(peer, request.Actor, request.Session);
            if (entry == null) return;
            if (!ValidId(request.Source) || !ValidId(request.Target) || !ValidId(request.Item)
                || request.TargetItem?.Length > 160 || request.Request <= 0) return;
            entry.Transfer(request.Session, request.Intent);
        });

        // 已入座但不能操作的本人收到关窗，防止本地仍在等待不会执行的交易。
        InventorySession Window(NetworkConnectionToClient peer, uint id, string session)
        {
            if (!ValidId(session)) return null;
            var entry = room.OwnedBy(peer, id)?.Inventory;
            if (entry == null && room.Syncing(peer, id) != null)
                peer.Send(new InventoryGroundMessage { Actor = id, Session = session, Closed = true });
            return entry;
        }
    }

    private static bool ValidId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 160;

    internal static void RegisterClient(OnlineSession session)
    {
        InventorySession Local(uint id)
        {
            var local = session.Local;
            return local != null && local.Actor.ActorId == id ? local.Inventory : null;
        }

        NetworkClient.ReplaceHandler<InventoryStateMessage>(message =>
            session.Find(message.Actor)?.Inventory.ReceiveState(message.State));
        NetworkClient.ReplaceHandler<InventorySelectionResult>(message =>
            Local(message.Actor)?.ConfirmSelection(message));
        NetworkClient.ReplaceHandler<InventoryShotMessage>(message =>
        {
            var entry = Local(message.Actor);
            if (entry != null && !entry.Role.ApplyShot(message.Shot)) entry.Refresh();
        });
        NetworkClient.ReplaceHandler<InventoryGroundMessage>(message =>
            Local(message.Actor)?.ReceiveGround(message));
        NetworkClient.ReplaceHandler<InventoryReceipt>(message =>
            Local(message.Actor)?.ReceiveReceipt(message));
    }
}
