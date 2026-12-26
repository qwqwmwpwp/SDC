using System.Collections.Generic;
using Mirror;
using UnityEngine;
using Seat = MatchRoom.Seat;

// 仅保存这次订阅的有效区间和实际发出的首个端点。所有席位共享角色的运动历史。
internal readonly struct ObservationWindow
{
    internal readonly double Start, End;
    internal readonly uint Epoch, Sequence;

    internal ObservationWindow(double start, uint epoch, uint sequence, double end = double.PositiveInfinity)
    {
        Start = start;
        End = end;
        Epoch = epoch;
        Sequence = sequence;
    }

    internal bool Contains(double time) => Start <= time && time < End;
}

// 主机按连接维护公开副本。订阅消失只销毁接收端副本，不撤销角色、控制权或库存。
internal sealed class ActorInterest
{
    private const int Lead = 20;
    internal static float PrefetchRadius(float viewDistance) => viewDistance + Lead;
    private const double DistantInterval = 1d / 8d;
    private readonly IReadOnlyList<Seat> seats;
    private readonly int combatDistance;
    private uint nextObservation;

    internal sealed class Subscription
    {
        internal uint Observation;
        internal ObservationWindow Window;
        internal bool Nearby;
        internal double NextMotion;
        internal Vector3 Target;
        internal MovementMode Mode;
        internal bool Blocked;
    }

    internal ActorInterest(IReadOnlyList<Seat> seats, int combatDistance)
    {
        this.seats = seats;
        this.combatDistance = combatDistance;
    }

    // 首批、补入和战斗中的接近共用同一条建副本路径。本人在 Attach 末尾单独建立。
    internal void Refresh(Seat seat, PlayerSync sync, Vector3 center)
    {
        var record = sync.Actor.Record;
        uint id = record.Id;
        // 只读已发布的位置，摄像机、模型插值与布娃娃不能改变订阅范围。
        float distanceSq = (center - record.Position).sqrMagnitude;
        bool observed = seat.Observed.TryGetValue(id, out var subscription);
        float radius = PrefetchRadius(sync.Session.Room.ViewDistance) + (observed ? Lead : 0f);
        if (distanceSq > radius * radius)
        {
            if (observed)
            {
                // 只为已经开火的在途请求保留区间，立即停止后续同步。
                var window = subscription.Window;
                seat.Departed.Add((id, new ObservationWindow(window.Start, window.Epoch, window.Sequence,
                    Time.unscaledTimeAsDouble)));
                Forget(seat, id);
            }
            return;
        }

        float fullRate = combatDistance + (subscription?.Nearby == true ? 5 : 0);
        bool near = distanceSq <= fullRate * fullRate;
        if (!observed)
        {
            subscription = new Subscription { Observation = ++nextObservation, Nearby = near };
            seat.Observed.Add(id, subscription);
            var first = sync.Session.SendSpawn(seat.Peer, sync, subscription.Observation);
            subscription.Window = new ObservationWindow(Time.unscaledTimeAsDouble, first.Epoch, first.Sequence);
            return;
        }

        // 进入交战区时即使前一份快照因远距限频被跳过，也立刻补齐最新基线。
        if (near && !subscription.Nearby && sync.HasEntered && !sync.Actor.IsDead && !sync.PendingHandoff)
            seat.Peer.Send(new MovementUpdate
            {
                Id = id, Observation = subscription.Observation, State = sync.SpawnMotion()
            });
        subscription.Nearby = near;
    }

    // 按退订顺序追加。过期项批量移除，无需为每个条目维护计时器。
    internal static void Expire(Seat seat)
    {
        var list = seat.Departed;
        double cutoff = Time.unscaledTimeAsDouble - MotionSync.ShotHistoryWindow;
        int count = 0;
        while (count < list.Count && list[count].Window.End <= cutoff) count++;
        if (count > 0) list.RemoveRange(0, count);
    }

    // 观察期与已退订的回查期都结束后，才允许释放实体和射击历史。
    internal bool Retained(uint id)
    {
        var cutoff = Time.unscaledTimeAsDouble - MotionSync.ShotHistoryWindow;
        for (int i = 0; i < seats.Count; i++)
        {
            var seat = seats[i];
            if (seat.Observed.ContainsKey(id)) return true;
            foreach (var retired in seat.Departed)
                if (retired.Id == id && retired.Window.End > cutoff) return true;
        }
        return false;
    }

    internal void Forget(uint id)
    {
        for (int i = 0; i < seats.Count; ++i) Forget(seats[i], id);
    }

    // 结束操作或退出观战时一次清空公开副本，不沿用上一位观察对象的射击历史。
    internal void Stop(Seat seat)
    {
        if (seat.Observed.Count == 0) return;
        foreach (uint id in seat.Observed.Keys) seat.Peer.Send(new LeaveActor { Id = id });
        seat.Observed.Clear();
        seat.Departed.Clear();
    }

    private static void Forget(Seat seat, uint id)
    {
        if (seat.Observed.Remove(id)) seat.Peer.Send(new LeaveActor { Id = id });
    }

    // 装备外观全量快照可能包含改装树。没有旁观者时跳过构造。
    internal bool HasRecipient(uint id, NetworkConnectionToClient excluded)
    {
        for (int i = 0; i < seats.Count; ++i)
            if (CanSend(seats[i], id, excluded)) return true;
        return false;
    }

    private static bool CanSend(Seat seat, uint id, NetworkConnectionToClient excluded) =>
        seat.Peer != excluded && seat.Peer?.isReady == true && seat.Observed.ContainsKey(id);

    // 除运动外，出生、装备、控制、伤害、射击和离开都走同一条可靠有序通道。
    internal void Send<T>(uint id, T message, NetworkConnectionToClient excluded = null)
        where T : struct, NetworkMessage
    {
        for (int i = 0; i < seats.Count; ++i)
        {
            var seat = seats[i];
            if (CanSend(seat, id, excluded)) seat.Peer.Send(message);
        }
    }

    // 有实际接收者才采样一次。本人预测期间不回放上行位置，主机接管时本人照常接收。
    internal void SendMotion(PlayerSync sync)
    {
        if (sync.Actor.IsDead) return;
        uint id = sync.Actor.ActorId;
        // 交接只等待原操作者的末帧。旁观者仍要看到主机推进中的制动和倒地。
        var excluded = sync.Replica || sync.PendingHandoff ? sync.Owner : null;
        bool sampled = false;
        MotionState state = default;
        double now = Time.unscaledTimeAsDouble;
        for (int i = 0; i < seats.Count; ++i)
        {
            var seat = seats[i];
            if (seat.Peer == excluded || seat.Peer?.isReady != true ||
                !seat.Observed.TryGetValue(id, out var subscription)) continue;
            if (!sampled)
            {
                if (!sync.TrySampleMotion(out state)) return;
                sampled = true;
            }
            // 只裁剪外圈的持续运动。起停、转向、碰墙与模式切换仍能立即送达。
            if (!subscription.Nearby && now < subscription.NextMotion && subscription.Mode == state.Mode &&
                subscription.Blocked == state.Blocked &&
                (subscription.Target - state.Target).sqrMagnitude < 0.25f) continue;
            subscription.Target = state.Target;
            subscription.Mode = state.Mode;
            subscription.Blocked = state.Blocked;
            // 按原节拍推进，避免帧量化使 25 Hz 采样下的 8 Hz 网络发送长期落在 6.25 Hz。
            double next = subscription.NextMotion + DistantInterval;
            subscription.NextMotion = subscription.Nearby || now < subscription.NextMotion || next <= now
                ? now + DistantInterval : next;
            seat.Peer.Send(new MovementUpdate
            {
                Id = id, State = state, Observation = subscription.Observation
            }, Channels.Unreliable);
        }
    }
}
