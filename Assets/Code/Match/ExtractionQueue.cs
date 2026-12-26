using System;
using System.Collections.Generic;
using RPG4.Backpack.Items;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 名单只存当前仍在区内的参战者。资格按进入先后分配，批次截止时间不随递补重置。
internal sealed class ExtractionQueue
{
    // 单次在场期间才有效。离区后移除整项，重新进区不会继承时间、票据或排队位置。
    private sealed class Entry
    {
        internal readonly RaidParticipant Member;
        internal readonly RoleLoadoutController Role;
        internal readonly double Arrival;
        internal double Due;
        internal ItemId Pass;
        internal bool Pay;
        internal long MissingAt = -1;

        internal Entry(RaidParticipant member, double time)
        {
            Member = member;
            Role = member.Actor.Inventory.Role;
            Arrival = time;
        }
    }

    private readonly List<Entry> line = new();
    private readonly ExtractionPoint point;
    private readonly int index;
    private readonly bool batched;
    private readonly double wait, duration;
    private double available, departure;
    private int occupied;

    internal ExtractionQueue(ExtractionPoint point, int index, double duration)
    {
        this.point = point;
        this.index = index;
        this.duration = duration;
        wait = Math.Max(.5, point.wait);
        available = Math.Max(0, point.opensAfter);
        batched = point.capacity > 0 || point.pass == PassPolicy.Public || point.interval > 0;
    }

    internal bool Contains(Vector3 feet) => point.Contains(feet);

    private Entry Find(RaidParticipant member)
    {
        foreach (var entry in line)
            if (entry.Member == member) return entry;
        return null;
    }

    internal bool HasSeat(RaidParticipant member) => Find(member)?.Due > 0;

    internal void RequestPass(RaidParticipant member)
    {
        if (point.pass == PassPolicy.Public && departure == 0 && Find(member) is { } entry)
            entry.Pay = true;
    }

    internal void Join(RaidParticipant member, double time)
    {
        if (member.Queue == this) return;
        member.Queue?.Leave(member);
        line.Add(new Entry(member, time));
        member.Queue = this;
    }

    internal void Leave(RaidParticipant member)
    {
        if (Find(member) is { } entry) Remove(entry);
    }

    internal void Clear()
    {
        while (line.Count > 0) Remove(line[line.Count - 1]);
    }

    // 队列先解除引用，再通知库存。避免监听者关窗时看到已经作废的名额。
    private void Remove(Entry entry)
    {
        if (entry.Due > 0) occupied--;
        entry.Member.Queue = null;
        line.Remove(entry);
        Release(entry);
    }

    // 预占本身会触发库存规则通知。通知若异常，仍要按原实例号撤销可能已成功的占用。
    private static bool Reserve(Entry entry)
    {
        if (!entry.Role || entry.MissingAt == entry.Role.Revision) return false;
        if (!BattleInventory.TryFindPass(entry.Role, out var id))
        {
            entry.MissingAt = entry.Role.Revision;
            return false;
        }
        entry.MissingAt = -1;
        entry.Pass = id;
        try
        {
            if (entry.Role.TryReserveConsumable(id, entry.Member.Id, out _, out _)) return true;
            entry.Pass = default;
        }
        catch (Exception error)
        {
            Release(entry);
            Debug.LogException(error);
        }
        return false;
    }

    private static void Release(Entry entry)
    {
        var id = entry.Pass;
        entry.Pass = default;
        if (!id.IsValid || !entry.Role) return;
        try { entry.Role.ReleaseConsumableReservation(id, entry.Member.Id); }
        catch (Exception error) { Debug.LogException(error); }
    }

    // 状态只在库存提交成功后变化，因此库存回调无需提前发布出场结果或补发物品。
    private sealed class Ticket : IReservedConsumeEffect
    {
        internal static readonly Ticket Instance = new();
        public bool TryCommit(out string error) { error = null; return true; }
        public void Rollback() { }
        public void Publish() { }
    }

    private static bool Consume(Entry entry)
    {
        try
        {
            if (!entry.Role.TryConsumeReserved(entry.Pass, entry.Member.Id, Ticket.Instance, out _)) return false;
            entry.Pass = default;
            return true;
        }
        catch (Exception error) { Debug.LogException(error); return false; }
        finally { Release(entry); }
    }

    // 固定班次直接按局时找最近一班，即使没人进区也能准确报告末班车。
    private void OpenBatch(double time)
    {
        if (time < available || departure > 0) return;
        if (point.pass == PassPolicy.Public)
        {
            foreach (var entry in line)
            {
                if (!entry.Pay || !Reserve(entry) || !Consume(entry)) continue;
                departure = time + Math.Max(0, point.boarding) + wait;
                break;
            }
            return;
        }
        double cycle = wait + Math.Max(0, point.interval);
        double start = available + Math.Floor((time - available) / cycle) * cycle;
        if (time < start + wait) departure = start + wait;
        else available = start + cycle;
    }

    // 递补者仍须在本批发车前满足连续停留时间。局时截止后只让正式名单继续。
    internal void Step(double time, bool closed)
    {
        if (!closed)
        {
            if (batched) OpenBatch(time);
            if (batched ? departure > 0 : time >= available)
            {
                foreach (var entry in line)
                {
                    if (point.capacity > 0 && occupied >= point.capacity) break;
                    if (entry.Due > 0 || batched && !InTime(entry.Arrival)) continue;
                    if (point.pass == PassPolicy.Personal && !Reserve(entry)) continue;
                    entry.Due = batched ? departure : time + wait;
                    occupied++;
                }
            }
        }
        for (int i = line.Count - 1; i >= 0; i--)
        {
            var entry = line[i];
            entry.Pay = false;
            if (entry.Due <= 0 || time < entry.Due) continue;
            if (!entry.Pass.IsValid || Consume(entry)) entry.Member.Escaped = true;
            Remove(entry);
        }
        if (departure > 0 && time >= departure)
        {
            available = departure + Math.Max(0, point.interval);
            departure = 0;
        }
    }

    private bool InTime(double arrival) => arrival + wait <= departure + .00001;
    private double NextOpening => departure > 0 ? departure + Math.Max(0, point.interval) : available;

    // 仅当本局内仍有申请机会时引导新人等待。已在队中的人可能仍有本批递补资格。
    internal ExitStatus Snapshot(double time)
    {
        var state = new ExitStatus
        {
            Capacity = point.capacity, Pass = point.pass,
            Slots = Math.Max(0, point.capacity - occupied), Waiting = line.Count - occupied
        };
        bool missed = departure > 0 && !InTime(time);
        if (time >= duration || (missed || departure == 0) && NextOpening >= duration)
            state.Phase = ExitPhase.Ended;
        else if (missed || time < available)
        {
            state.Phase = ExitPhase.Waiting;
            state.OpensIn = (float)(NextOpening - time);
        }
        else if (point.pass == PassPolicy.Public && departure == 0) state.Phase = ExitPhase.PublicPass;
        else if (point.capacity > 0 && occupied >= point.capacity) state.Phase = ExitPhase.Full;
        else state.Phase = ExitPhase.Open;
        return state;
    }

    // 只写个人资格。公共班次和物资存量使用本轮共享快照。
    internal void Describe(RaidParticipant member, double time, ref RaidStatus status)
    {
        var entry = Find(member);
        if (entry == null) return;
        status.Point = index;
        if (entry.Due > 0)
        {
            status.Place = ExitPlace.Extracting;
            status.Countdown = (float)Math.Max(0, entry.Due - time);
        }
        else if (time < available || time >= duration) return;
        else if (point.pass == PassPolicy.Public && departure == 0)
        {
            if (BattleInventory.TryFindPass(entry.Role, out _)) status.Place = ExitPlace.CanPay;
        }
        else if (!batched || InTime(entry.Arrival))
        {
            if (point.pass == PassPolicy.Personal && !BattleInventory.TryFindPass(entry.Role, out _))
                status.Place = ExitPlace.NeedPass;
            else
            {
                status.Place = NextOpening >= duration ? ExitPlace.LastStandby : ExitPlace.Standby;
                foreach (var other in line)
                {
                    if (other == entry) break;
                    if (other.Due == 0 && other.MissingAt < 0) status.Ahead++;
                }
            }
        }
    }
}
