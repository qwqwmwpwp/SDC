using Mirror;
using UnityEngine;

// 角色编号只用于主机下行。上行请求的操作者始终由连接解析。
internal struct MovementUpload : NetworkMessage { public MotionState State; }
internal struct MovementUpdate : NetworkMessage { public uint Id; public MotionState State; }
internal struct MovementCorrection : NetworkMessage { public MotionState State; }
internal struct LastMovement : NetworkMessage { public MotionState State; }

internal struct LifeState : NetworkMessage
{
    public uint Id;
    public float Health;
    public float[] Damage;
    public Vector3 Direction;
}

internal struct HitReaction : NetworkMessage
{
    public uint Id;
    public HitRegion Region;
    public Vector3 Direction;
    public float Lateral;
    public bool Heavy;
}

// 状态在交接时可靠发送。倒下、卧地、起身由主机判定，各端沿阶段内的实际时间推进表现。
internal struct ControlState
{
    public uint Version, Sequence;
    public BodyStage Stage;
    public bool Stagger, Dead, FaceDown, Low;
    public float Elapsed, Duration;
    public bool Full => Stage != BodyStage.Standing || Dead;
    public bool Blocked => Full || Stagger;
}

internal struct ControlChange : NetworkMessage
{
    public uint Id;
    public ControlState Control;
    public MotionState Motion;
}

// 生命、死亡方向和最终运动基线随同一个可靠包生效，避免拆成两个物理步。
internal struct DeathState : NetworkMessage
{
    public ControlChange Change;
    public LifeState Life;
}

internal static class ActorMessages
{
    internal static void RegisterServer(MatchRoom room)
    {
        NetworkServer.RegisterHandler<MovementUpload>((peer, message) =>
        {
            var owner = room.OwnedBy(peer);
            owner?.AcceptMotion(message.State);
        });
        NetworkServer.RegisterHandler<LastMovement>((peer, message) =>
        {
            var owner = room.OwnedBy(peer);
            if (owner?.FinishHandoff(message.State) == true) Broadcast(owner);
        });
    }

    internal static void RegisterClient(OnlineSession session)
    {
        // 不可靠运动可能越过放行消息。未激活角色尚无刚体驱动，直接忽略。
        PlayerSync Active(uint id)
        {
            var sync = session.Find(id);
            return sync != null && sync.Actor && sync.Actor.isActiveAndEnabled ? sync : null;
        }
        NetworkClient.RegisterHandler<MovementUpdate>(m => Active(m.Id)?.PushMotion(m.State));
        NetworkClient.RegisterHandler<MovementCorrection>(m =>
        {
            var local = session.Local;
            if (local != null && local.Actor && local.Actor.isActiveAndEnabled) local.CorrectMotion(m.State);
        });
        NetworkClient.RegisterHandler<ControlChange>(m => Active(m.Id)?.ReceiveControl(m));
        NetworkClient.RegisterHandler<LifeState>(m => Active(m.Id)?.ReceiveHealth(m));
        NetworkClient.RegisterHandler<HitReaction>(m => Active(m.Id)?.ReceiveReaction(m));
        NetworkClient.RegisterHandler<DeathState>(m =>
        {
            var victim = Active(m.Change.Id);
            if (victim == null) return;
            victim.ReceiveControl(m.Change);
            victim.ReceiveHealth(m.Life);
        });
    }

    internal static void Upload(PlayerSync owner)
    {
        if (!owner.Actor.IsDead && !owner.Replica && NetworkClient.isConnected && owner.TrySampleMotion(out var state))
            NetworkClient.Send(new MovementUpload { State = state }, Channels.Unreliable);
    }

    // 拥有者只接收纠偏或强制运动，不用本人刚上传的旧快照覆盖新输入。
    internal static void Broadcast(PlayerSync sync)
    {
        if (sync.Actor.IsDead || sync.PendingHandoff || !sync.TrySampleMotion(out var state)) return;
        var update = new MovementUpdate { Id = sync.Actor.ActorId, State = state };
        OnlineSession.SendExcept(update, sync.Replica ? sync.Owner : null, Channels.Unreliable);
    }

    internal static void React(uint id, in ReactionDemand hit)
    {
        NetworkServer.SendToAll(new HitReaction
        {
            Id = id, Region = hit.Region, Direction = hit.Direction, Lateral = hit.Lateral, Heavy = hit.Heavy
        }, sendToReadyOnly: true);
    }
}
