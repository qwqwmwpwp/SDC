using System.Collections.Generic;
using Mirror;
using RPG4.Backpack.Equipment;
using RPG4.Backpack.Items;
using UnityEngine;

// 只有本机操作者或主机 AI 发起射击。主机远端角色收到请求后才创建校验状态。
internal sealed class CombatNetwork : IFirearmRequests
{
    private readonly PlayerSync sync;
    // 每个客机只为本人建立预测请求端。
    internal CombatNetwork(PlayerSync sync) => this.sync = sync;

    // 可靠通道保持选槽、开火和换弹的相对顺序。发起人始终由连接解析。
    internal static void RegisterServer(MatchRoom room)
    {
        NetworkServer.RegisterHandler<CombatShotRequest>((sender, message) =>
        {
            var order = message.Order;
            var authority = Resolve(room, sender, order);
            if (authority == null)
            {
                if (room.Syncing(sender, order.Actor) == null) return;
            }
            else
            {
                if (!authority.Take(order) || authority.TryFire(message)) return;
                authority.CorrectInventory();
            }
            sender.Send(new CombatShotRejected { Actor = order.Actor, Weapon = order.Weapon, Request = order.Request });
        });
        NetworkServer.RegisterHandler<CombatReloadRequest>((sender, message) =>
        {
            var order = message.Order;
            var authority = Resolve(room, sender, order);
            if (authority == null)
            {
                if (!message.Cancel && room.Syncing(sender, order.Actor) != null)
                    ReplyReload(sender, order.Actor, order.Weapon, order.Request, false);
                return;
            }
            if (message.Cancel) authority.Cancel(order);
            else if (authority.Take(order) && !authority.BeginReload(order))
                ReplyReload(sender, order.Actor, order.Weapon, order.Request, false);
        });
    }

    // 由发送连接取得已入场的受控角色。
    private static CombatAuthority Resolve(MatchRoom room, NetworkConnectionToClient sender, in CombatOrder order)
    {
        var owner = room.OwnedBy(sender, order.Actor);
        if (owner == null) return null;
        return owner.RemoteCombat ??= new CombatAuthority(owner);
    }

    // 确认原枪原申请，迟到回执不影响新动作。
    internal static void ReplyReload(NetworkConnectionToClient sender, uint actor, ulong weapon, ulong request, bool completed)
    {
        sender.Send(new CombatReloadResult
        {
            Actor = actor, Weapon = weapon, Request = request, Completed = completed
        });
    }

    // 只向其他观察者广播射击表现。
    internal static void BroadcastShot(PlayerSync shooter, ItemId weapon) =>
        shooter.Session.Server.Interest.Send(shooter.Actor.ActorId,
            new CombatShotPlayed { Actor = shooter.Actor.ActorId, Weapon = weapon.Value }, shooter.Owner);

    internal static void ReplyHit(NetworkConnectionToClient sender, in CombatOrder order, ShotOutcome outcome) =>
        sender.Send(new CombatHitConfirmed { Actor = order.Actor, Request = order.Request, Outcome = outcome });

    // 分开处理旁观表现和本人的预测修正。
    internal static void RegisterClient(OnlineSession session)
    {
        CharacterEquipment LocalEquipment(uint actorId)
        {
            var actor = session.Local?.Actor;
            return actor && actor.ActorId == actorId ? actor.GetComponent<CharacterEquipment>() : null;
        }

        NetworkClient.RegisterHandler<CombatShotPlayed>(message =>
        {
            var actor = session.Find(message.Actor)?.Actor;
            if (!actor || actor.IsLocal || !actor.TryGetComponent(out CharacterEquipment equipment) ||
                !equipment.TryCaptureShot(new ItemId(message.Weapon), out WeaponShotOrigin origin)) return;
            actor.WeaponMount.PlayRemoteShot(origin);
        });
        NetworkClient.RegisterHandler<CombatShotRejected>(message =>
        {
            var equipment = LocalEquipment(message.Actor);
            if (equipment) equipment.FirearmInventory?.RejectShot(new ItemId(message.Weapon), message.Request);
        });
        // 本连接内可靠有序。死亡同步可能先于击杀回执，松开瞄准、换枪也不撤销已结算的命中。
        ulong lastConfirmedShot = 0;
        NetworkClient.RegisterHandler<CombatHitConfirmed>(message =>
        {
            var actor = session.Local?.Actor;
            if (!actor || actor.ActorId != message.Actor || message.Request <= lastConfirmedShot) return;
            lastConfirmedShot = message.Request;
            ShotFeedback.Publish(actor, message.Outcome);
        });
        NetworkClient.RegisterHandler<CombatReloadResult>(message =>
        {
            var actor = session.Local?.Actor;
            if (actor && actor.ActorId == message.Actor)
                actor.Combat?.ResolveReload(new ItemId(message.Weapon), message.Request, message.Completed);
        });
    }

    private bool Connected => sync.Actor && sync.Session.Local == sync && NetworkClient.isConnected && sync.Session.CanPlay;
    public bool CanRequest => Connected && !sync.Replica;

    // 提交时采集控制周期与同步时间。
    private CombatOrder Order(ItemId weapon, ulong request) => new CombatOrder
    {
        Actor = sync.Actor.ActorId, Control = sync.ControlVersion, Weapon = weapon.Value, Request = request,
        Time = NetworkTime.unscaledTime
    };

    // 房主与客机从同样的模型接触生成候选，弹丸序号固定，落空保留空目标。
    internal static CombatShotRequest DescribeShot(PlayerSync sync, in WeaponShot shot, in WeaponShotOrigin origin,
        Ray sight, Vector3 forward, IReadOnlyList<BulletImpact> hits)
    {
        var pellets = new CombatContact[shot.PelletCount];
        for (int i = 0; i < hits.Count; ++i)
        {
            var hit = hits[i];
            if (!hit.Target.TryGetComponent(out Player target)) continue;
            var victim = sync.Session.Find(target.ActorId);
            if (victim != null && victim.Actor == target) pellets[hit.Pellet] = victim.DescribeContact(hit);
        }
        return new CombatShotRequest
        {
            Sequence = shot.Sequence, Shoulder = origin.Shoulder, Muzzle = origin.Muzzle.position,
            Sight = sight.direction, Forward = forward, Pellets = pellets
        };
    }

    public void SendShot(ulong request, in WeaponShot shot, in WeaponShotOrigin origin,
        Ray sight, Vector3 forward, IReadOnlyList<BulletImpact> hits)
    {
        var message = DescribeShot(sync, shot, origin, sight, forward, hits);
        message.Order = Order(shot.WeaponId, request);
        // Mirror 的时钟已有网络缓冲，只补上观察端运动插值多出的延迟。
        message.ViewDelay = (float)System.Math.Max(0d, MotionSync.ObserverDelay - NetworkClient.bufferTime);
        message.Motion = sync.CaptureMotion();
        NetworkClient.Send(message, Channels.Reliable);
    }

    // 撤销消息沿用开始换弹时的请求号。
    public void SendReload(ItemId weapon, ulong request, bool cancel)
    {
        // 输入中断或死亡后仍需允许发送原申请的取消消息。
        if (!Connected) return;
        NetworkClient.Send(new CombatReloadRequest { Order = Order(weapon, request), Cancel = cancel },
            Channels.Reliable);
    }
}
