using Mirror;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using UnityEngine;

// 可靠通道保持选槽、每一发和换弹请求的相对顺序。角色由连接确定，消息中的编号只用于复核。
internal static class CombatNetwork
{
    internal static void RegisterServer()
    {
        NetworkServer.RegisterHandler<CombatShotRequest>(OnShot);
        NetworkServer.RegisterHandler<CombatReloadRequest>(OnReload);
    }

    internal static void RegisterClient()
    {
        NetworkClient.RegisterHandler<CombatShotPlayed>(OnPlayed);
        NetworkClient.RegisterHandler<CombatShotRejected>(OnRejected);
        NetworkClient.RegisterHandler<CombatReloadResult>(OnReloadResult);
    }

    internal static bool CanRequest(Player player) =>
        !MatchSession.IsServer && MatchSession.IsOnline && player && player.IsLocal && player.CanUseWeapon &&
        NetworkClient.isConnected && NetworkClient.ready;

    private static CombatOrder Order(Player player, ItemId weapon, ulong request) => new CombatOrder
    {
        Actor = player.NetId, Control = player.ControlVersion, Weapon = weapon.Value, Request = request,
        Time = NetworkTime.unscaledTime
    };

    internal static void SendShot(Player player, ulong request, in WeaponShot shot, in WeaponShotOrigin origin,
        Ray sight, Vector3 forward, CombatContact[] pellets)
    {
        NetworkClient.Send(new CombatShotRequest
        {
            Order = Order(player, shot.WeaponId, request), Sequence = shot.Sequence,
            Motion = player.CaptureMotion(),
            Muzzle = origin.Muzzle.position, Sight = sight.direction, Forward = forward, Pellets = pellets
        }, Channels.Reliable);
    }

    internal static void SendReload(Player player, ItemId weapon, ulong request, bool cancel)
    {
        // 输入中断或死亡后仍需允许发送原申请的取消消息。
        if (!player || MatchSession.IsServer || !NetworkClient.isConnected || !NetworkClient.ready) return;
        NetworkClient.Send(new CombatReloadRequest { Order = Order(player, weapon, request), Cancel = cancel },
            Channels.Reliable);
    }

    private static CombatAuthority Resolve(NetworkConnectionToClient sender, in CombatOrder order)
    {
        if (!sender.isReady) return null;
        Player actor = MatchSession.OwnedBy(sender);
        if (!actor || actor.NetId != order.Actor || actor.IsBot || actor.IsLocal) return null;
        return actor.RemoteCombat ??= new CombatAuthority(actor);
    }

    private static void OnShot(NetworkConnectionToClient sender, CombatShotRequest message)
    {
        var order = message.Order;
        var authority = Resolve(sender, order);
        if (authority == null || authority.TryFire(message)) return;
        authority.CorrectInventory();
        sender.Send(new CombatShotRejected { Actor = order.Actor, Weapon = order.Weapon, Request = order.Request });
    }

    private static void OnReload(NetworkConnectionToClient sender, CombatReloadRequest message)
    {
        var order = message.Order;
        var authority = Resolve(sender, order);
        if (authority == null) return;
        if (message.Cancel) authority.Cancel(order);
        else if (!authority.BeginReload(order)) ReplyReload(sender, order, false);
    }

    internal static void ReplyReload(NetworkConnectionToClient sender, in CombatOrder order, bool completed)
    {
        sender.Send(new CombatReloadResult
        {
            Actor = order.Actor, Weapon = order.Weapon, Request = order.Request, Completed = completed
        });
    }

    internal static void BroadcastShot(Player actor, in WeaponShot shot)
    {
        if (!MatchSession.IsOnline || !MatchSession.IsServer) return;
        var played = new CombatShotPlayed { Actor = actor.NetId, Weapon = shot.WeaponId.Value };
        foreach (var peer in NetworkServer.connections.Values)
            if (peer.isReady && peer != actor.Owner) peer.Send(played);
    }

    private static void OnPlayed(CombatShotPlayed message)
    {
        if (MatchSession.IsServer) return;
        var actor = MatchSession.Find(message.Actor);
        if (!actor || actor.IsLocal || !actor.TryGetComponent(out CharacterEquipment equipment) ||
            !equipment.TryCaptureShot(new ItemId(message.Weapon), out WeaponShotOrigin origin)) return;
        equipment.PlayRemoteShot(origin);
    }

    private static CharacterEquipment LocalEquipment(uint actorId)
    {
        var actor = MatchSession.Find(actorId);
        return actor && actor.IsLocal && !MatchSession.IsServer ? actor.GetComponent<CharacterEquipment>() : null;
    }

    private static void OnRejected(CombatShotRejected message)
    {
        var equipment = LocalEquipment(message.Actor);
        if (equipment) equipment.FirearmInventory.RejectShot(new ItemId(message.Weapon), message.Request);
    }

    private static void OnReloadResult(CombatReloadResult message)
    {
        var equipment = LocalEquipment(message.Actor);
        if (equipment) equipment.FirearmInventory.ResolveReload(equipment.CurrentWeapon, new ItemId(message.Weapon),
            message.Request, message.Completed);
    }
}
