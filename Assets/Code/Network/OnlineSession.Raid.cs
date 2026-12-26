using System;
using Mirror;
using UnityEngine;
using Entry = MatchRoom.Entry;
using Seat = MatchRoom.Seat;

// 对局个人消息独立于角色副本。即使原角色已被回收，档案仍能接收并确认本局结果。
internal sealed partial class OnlineSession
{
    private struct ActionRequest : NetworkMessage { public RaidAction Action; }
    private struct StatusUpdate : NetworkMessage { public RaidStatus Status; }
    private struct PersonalResult : NetworkMessage { public RaidResult Result; }
    private struct ReceivedResult : NetworkMessage { public Guid Round; public uint Actor; }
    private struct ExcludedItems : NetworkMessage { public Guid Round; public uint Actor; public byte[] Data; }
    private struct RoundEnded : NetworkMessage { public Guid Round; public uint Unreleased; }

    internal event Action<RaidResult> ResultReceived;
    internal event Action<RaidStatus> StatusReceived;
    internal event Action RoundClosed;
    private bool settledClient, acknowledged, ended;
    private double closeDeadline, leaveAt;

    internal bool Accepting => !ended && (Room.Phase != RoomPhase.Playing || battle && battle.World.Round.Accepting);
    internal bool Playing(uint actor) => battle && battle.World.Round.IsPlaying(actor);
    internal RaidParticipant Participant(uint actor) => battle ? battle.World?.Round.Find(actor) : null;

    // 除生效中的本人操作外，终局后连接只能切换观战对象或确认结果。
    private void RegisterRaidServer()
    {
        NetworkServer.RegisterHandler<ActionRequest>((peer, message) =>
        {
            var seat = Server.Member(peer);
            if (seat == null || !peer.isReady || !battle) return;
            switch (message.Action)
            {
                case RaidAction.Abandon:
                case RaidAction.SubmitPass:
                    if (Server.OwnedBy(peer) == null) return;
                    break;
                case RaidAction.WatchNext:
                case RaidAction.StopWatching:
                    if (seat.Step != Entry.Settled || Participant(seat.Id)?.Playing != false) return;
                    break;
                default: return;
            }
            battle.World.Round.Request(seat.Id, message.Action);
        });
        // 未载图的重连者也能接收个人战果。唯一确认状态和去重均由参战记录负责。
        NetworkServer.RegisterHandler<ReceivedResult>((peer, message) =>
        {
            var seat = Server.Member(peer);
            if (seat?.Step != Entry.Settled || message.Round != Room.Id || message.Actor != seat.Id) return;
            battle.World.Round.Confirm(seat.Id);
        });
    }

    private void RegisterRaidClient()
    {
        NetworkClient.RegisterHandler<StatusUpdate>(m => StatusReceived?.Invoke(m.Status));
        NetworkClient.RegisterHandler<PersonalResult>(m =>
        {
            var result = m.Result;
            if (result.Round != Room.Id || result.Actor != Room.Self || result.Outcome == RaidOutcome.None) return;
            if (acknowledged) { ConfirmResult(result.Actor); return; }
            if (!Profile.Settled(result.Round, result.Actor) &&
                (Profile.PendingRound != result.Round || Profile.PendingActor != result.Actor))
            {
                DisconnectReason = "本局出战记录不匹配，已保留本机装备";
                return;
            }
            released = false;
            settledClient = true;
            ResultReceived?.Invoke(result);
        });
        NetworkClient.RegisterHandler<ExcludedItems>(m =>
        {
            if (!settledClient && m.Round == Room.Id && m.Actor == Room.Self)
                Profile.ExcludeRaid(Room.Id, Room.Self, m.Data);
        });
        NetworkClient.RegisterHandler<RoundEnded>(m =>
        {
            if (m.Round != Room.Id || ended) return;
            ended = true;
            returnKeys.Remove(m.Round);
            // 关房时未放行者仅解除本次准备锁，即使其他连接已结算也不要回滚其装备。
            if (!released && !settledClient && m.Unreleased != 0 && m.Unreleased == Room.Self)
                Profile.CancelEntry(m.Round, m.Unreleased);
            RoundClosed?.Invoke();
        });
    }

    internal void RequestRaid(RaidAction action)
    {
        if (IsServer || !NetworkClient.isConnected || !(released || settledClient)) return;
        NetworkClient.Send(new ActionRequest { Action = action });
    }

    internal void ConfirmResult(uint actor)
    {
        if (IsServer || !settledClient || actor != Room.Self) return;
        // 房间列表不再将已结算的对局显示为可重连。
        returnKeys.Remove(Room.Id);
        acknowledged = true;
        if (NetworkClient.isConnected)
            NetworkClient.Send(new ReceivedResult { Round = Room.Id, Actor = actor });
    }

    // 观战中心来自规则已批准的存活队友。只改变本连接的公开订阅，不接管对方角色。
    private bool ObservationCenter(Seat seat, out Vector3 center)
    {
        var observer = seat.Sync;
        if (seat.Step == Entry.Settled)
        {
            uint target = battle.World.Round.Watching(seat.Id);
            observer = target != 0 && Playing(target) ? Find(target) : null;
        }
        center = observer?.Actor.Record.Position ?? default;
        return observer != null;
    }

    internal void RemoveViewer(uint actor)
    {
        if (battle) battle.World.Round.SetViewer(actor, false);
    }

    internal void PublishRaid(uint actor, RaidStatus status)
    {
        var seat = Server.FindSeat(actor);
        if (seat?.Peer?.isReady != true || seat.Step is not (Entry.Playing or Entry.Settled)) return;
        seat.Peer.Send(new StatusUpdate { Status = status });
    }

    // 先封闭上行许可，再撤销原操作者；尸体与公共外观仍可供其他人观察。
    internal void FinishActor(uint actor)
    {
        var seat = Server.FindSeat(actor);
        if (seat == null || seat.Step == Entry.Settled) return;
        var sync = seat.Sync;
        bool canObserve = seat.Step == Entry.Playing && seat.Peer?.isReady == true;
        Server.Retire(seat);
        if (canObserve) battle.World.Round.SetViewer(actor, true);
        if (sync?.Owner != null) sync.SetRemoteOwner(null);
    }

    // 先交付本人结果，随后卸下旧视野内的副本。离线时只在重连后补发。
    internal void SendResult(uint actor)
    {
        var seat = Server.FindSeat(actor);
        if (seat?.Peer == null) return;
        DeliverResult(seat.Peer, actor);
        Server.Interest.Stop(seat);
    }

    internal void DeliverResult(NetworkConnectionToClient peer, uint actor)
    {
        var member = Participant(actor);
        if (member != null && !member.Playing)
            peer.Send(new PersonalResult { Result = member.Result });
    }

    // 排除表是累计快照，离线期间只保留最新一份，重连放行后再补发。
    internal void SendExclusion(uint actor, byte[] data)
    {
        if (actor == Room.Self) return;
        var seat = Server.FindSeat(actor);
        if (seat == null || seat.Step == Entry.Settled) return;
        seat.Exclusions = data;
        if (seat.Step == Entry.Playing)
            seat.Peer.Send(new ExcludedItems { Round = Room.Id, Actor = actor, Data = data });
    }

    // 在线结算先等回执，失联者不阻止关房。结束通知要留出 Mirror 批量发送的时机。
    private void CloseRound()
    {
        if (!IsServer || !battle || !battle.World.Round.Finished || leaveAt > 0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (closeDeadline == 0) closeDeadline = now + 3d;
        if (now < closeDeadline)
        {
            foreach (var peer in NetworkServer.connections.Values)
                if (Server.Member(peer) is { Step: Entry.Settled } seat &&
                    Participant(seat.Id) is { Confirmed: false }) return;
        }
        NotifyClosure();
        leaveAt = now + .25;
    }

    // 主机取消首批载入和正常关局使用同一通知，只有从未获准进入的成员能直接解除准备锁。
    internal void NotifyClosure()
    {
        if (!IsServer || ended) return;
        ended = true;
        foreach (var peer in NetworkServer.connections.Values)
        {
            var seat = Server.Member(peer);
            if (seat == null) continue;
            bool unreleased = seat.Step is not (Entry.Playing or Entry.Settled) &&
                (seat.Initial || Participant(seat.Id) == null);
            peer.Send(new RoundEnded { Round = Room.Id, Unreleased = unreleased ? seat.Id : 0 });
        }
    }

    internal bool CanClose
    {
        get
        {
            CloseRound();
            return leaveAt > 0 && Time.realtimeSinceStartupAsDouble >= leaveAt;
        }
    }
}
