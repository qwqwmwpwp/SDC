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

internal static class ActorMessages
{
    internal static void RegisterServer()
    {
        NetworkServer.RegisterHandler<MovementUpload>((peer, message) =>
        {
            var owner = MatchSession.OwnedBy(peer);
            if (owner) owner.AcceptMotion(message.State);
        });
        NetworkServer.RegisterHandler<LastMovement>((peer, message) =>
        {
            var owner = MatchSession.OwnedBy(peer);
            if (owner && owner.FinishHandoff(message.State)) Broadcast(owner);
        });
    }

    internal static void RegisterClient()
    {
        NetworkClient.RegisterHandler<MovementUpdate>(m => MatchSession.Find(m.Id)?.PushMotion(m.State));
        NetworkClient.RegisterHandler<MovementCorrection>(m => MatchSession.Local?.CorrectMotion(m.State));
        NetworkClient.RegisterHandler<ControlChange>(m => MatchSession.Find(m.Id)?.ReceiveControl(m));
        NetworkClient.RegisterHandler<LifeState>(m => MatchSession.Find(m.Id)?.ReceiveHealth(m));
        NetworkClient.RegisterHandler<HitReaction>(m => MatchSession.Find(m.Id)?.ReceiveReaction(m));
    }

    internal static void Upload(Player owner)
    {
        if (!owner.IsDead && !owner.Replica && NetworkClient.isConnected && owner.TrySampleMotion(out var state))
            NetworkClient.Send(new MovementUpload { State = state }, Channels.Unreliable);
    }

    // 拥有者只接收纠偏或强制运动，不用本人刚上传的旧快照覆盖新输入。
    internal static void Broadcast(Player actor)
    {
        if (actor.IsDead || actor.PendingHandoff || !actor.TrySampleMotion(out var state)) return;
        var update = new MovementUpdate { Id = actor.NetId, State = state };
        foreach (var peer in NetworkServer.connections.Values)
            if (peer.isReady && !(actor.Owner == peer && actor.Replica))
                peer.Send(update, Channels.Unreliable);
    }

    internal static void React(uint id, in ReactionDemand hit)
    {
        NetworkServer.SendToAll(new HitReaction
        {
            Id = id, Region = hit.Region, Direction = hit.Direction, Lateral = hit.Lateral, Heavy = hit.Heavy
        }, sendToReadyOnly: true);
    }
}
