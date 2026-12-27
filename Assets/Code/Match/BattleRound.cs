using System;
using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 仅正式放行的人进入这张表。离开席位、销毁实例或切换视角均不会清除本局结果。
internal sealed class RaidParticipant
{
    internal readonly uint Id;
    internal readonly int Faction;
    internal Player Actor;
    internal ExtractionQueue Queue;
    internal bool Abandon, Escaped;
    internal uint Watching;
    internal bool CanWatch;
    internal RaidResult Result;
    internal List<(uint owner, string original)> Exports;
    internal bool Confirmed;

    internal RaidParticipant(Player actor)
    {
        Actor = actor;
        Id = actor.ActorId;
        Faction = actor.Faction;
    }

    internal bool Playing => Result.Outcome == RaidOutcome.None;
}

// 单机与房主共用的判定。场景和网络仅提供已发布的角色及个人结果的传输。
internal sealed class BattleRound
{
    private readonly Battlefield map;
    private readonly InventoryGround ground;
    private readonly Dictionary<uint, RaidParticipant> players = new();
    private readonly List<RaidParticipant> active = new();
    private readonly List<RaidParticipant> viewers = new();
    private readonly BattleSettlement settlement = new();
    private readonly ExtractionQueue[] exits;
    private readonly ExitStatus[] routes;
    private readonly double duration;
    private double startedAt, nextUpdate;
    private Guid round;
    private bool started, rosterDirty;
    internal bool Finished { get; private set; }
    internal bool Accepting => !Finished && (!started || Elapsed < duration);
    private double Elapsed => Time.timeAsDouble - startedAt;

    internal event Action<uint, RaidStatus> Status;
    internal event Action<uint, byte[]> Excluded;
    internal event Action<RaidParticipant> Settled;
    internal event Action RosterChanged;

    internal BattleRound(Battlefield map, InventoryGround ground)
    {
        this.map = map;
        this.ground = ground;
        duration = Math.Max(1, map.duration);
        exits = new ExtractionQueue[map.exits.Length];
        routes = new ExitStatus[exits.Length];
        for (int i = 0; i < exits.Length; i++) exits[i] = new ExtractionQueue(map.exits[i], i, duration);
    }

    internal void Configure(Guid id) => round = id;

    // 物品树在角色接管前登记来源，预加载和重连没有额外的出战记录。
    internal void Register(uint id, LoadoutKit kit) => settlement.Register(id, kit);

    internal void Start(double now)
    {
        startedAt = now;
        started = true;
    }

    internal void Enter(Player actor)
    {
        if (actor.IsBot || players.ContainsKey(actor.ActorId)) return;
        var member = new RaidParticipant(actor);
        players.Add(member.Id, member);
        active.Add(member);
        rosterDirty = true;
    }

    internal bool IsPlaying(uint actor) =>
        players.TryGetValue(actor, out var member) && member.Playing;

    // 首批预留位置时尚未开局。开局后只计算已参战的活人（含断线者）和存活 AI。
    internal bool CountsForCombat(BattleActor actor) =>
        !actor.Life.Dead && (!started || actor.BotIndex >= 0 || IsPlaying(actor.Id));

    internal uint Watching(uint actor) =>
        players.TryGetValue(actor, out var member) ? member.Watching : 0;

    internal RaidParticipant Find(uint id) => players.TryGetValue(id, out var member) ? member : null;

    // 记录持有唯一的领取状态。只处理本次结算冻结的跨玩家物品，不重新读取角色。
    internal void Confirm(uint id)
    {
        var member = Find(id);
        if (member == null || member.Playing || member.Confirmed || member.Result.Kit == null) return;
        member.Confirmed = true;
        settlement.Exported(member.Exports, Excluded);
        member.Exports = null;
    }

    // 拥有战场视图才能观战。只补领结果的连接和已离房的历史成员不再参与状态刷新。
    internal void SetViewer(uint id, bool enabled)
    {
        var member = Find(id);
        if (member == null || member.Playing) return;
        if (enabled)
        {
            if (viewers.Contains(member)) return;
            viewers.Add(member);
        }
        else
        {
            if (!viewers.Remove(member)) return;
            member.Watching = 0;
            member.CanWatch = false;
        }
        rosterDirty = true;
    }

    private uint NextTarget(RaidParticipant viewer)
    {
        uint first = 0, next = 0;
        foreach (var other in active)
        {
            if (other.Faction != viewer.Faction || other.Actor.IsDead) continue;
            if (first == 0 || other.Id < first) first = other.Id;
            if (other.Id > viewer.Watching && (next == 0 || next > other.Id)) next = other.Id;
        }
        return next != 0 ? next : first;
    }

    // 只登记意图。帧末已确认致死和离区后，才允许队列消耗凭证。
    internal void Request(uint id, RaidAction action)
    {
        if (Finished || !players.TryGetValue(id, out var member)) return;
        if (member.Playing)
        {
            if (action == RaidAction.Abandon) member.Abandon = true;
            if (action == RaidAction.SubmitPass && Accepting) member.Queue?.RequestPass(member);
            return;
        }
        if (!viewers.Contains(member)) return;
        if (action == RaidAction.WatchNext) member.Watching = NextTarget(member);
        else if (action == RaidAction.StopWatching) member.Watching = 0;
        else return;
        rosterDirty = true;
    }

    // 目标离场时自动切换。只在名单变化时重算能力和预取范围，避免为离房者重复查找队友。
    private void RefreshViewers()
    {
        rosterDirty = false;
        nextUpdate = 0;
        foreach (var member in active) member.Actor.Record.SpectatorRadius = 0;
        foreach (var viewer in viewers)
        {
            uint next = NextTarget(viewer);
            viewer.CanWatch = next != 0;
            if (viewer.Watching == 0) continue;
            if (!IsPlaying(viewer.Watching)) viewer.Watching = next;
            if (viewer.Watching != 0)
                players[viewer.Watching].Actor.Record.SpectatorRadius = ActorInterest.PrefetchRadius(map.ViewRadius);
        }
        try { RosterChanged?.Invoke(); }
        catch (Exception error) { Debug.LogException(error, map); }
    }

    // 只允许加入一个撤离点。候补及未获名额者不能跨过本局截止时刻。
    private void Locate(RaidParticipant member, double time, bool closed)
    {
        if (member.Actor.IsDead || member.Abandon)
        {
            member.Queue?.Leave(member);
            return;
        }
        Vector3 feet = member.Actor.Record.Position;
        if (member.Queue != null && !member.Queue.Contains(feet)) member.Queue.Leave(member);
        if (closed || member.Queue != null) return;
        foreach (var exit in exits)
            if (exit.Contains(feet))
            {
                exit.Join(member, time);
                return;
            }
    }

    private static RaidOutcome Outcome(RaidParticipant member, bool closed)
    {
        if (member.Actor.IsDead) return RaidOutcome.Dead;
        if (member.Abandon) return RaidOutcome.Abandoned;
        if (member.Escaped) return RaidOutcome.Extracted;
        if (closed && member.Queue?.HasSeat(member) != true) return RaidOutcome.Timeout;
        return RaidOutcome.None;
    }

    // 先撤销上行权限和活跃资格，再封存个人清单。掉落、网络与界面都不能回滚终局。
    private void Resolve(int index, RaidOutcome outcome, double time)
    {
        var member = active[index];
        var actor = member.Actor;
        member.Result = new RaidResult
        {
            Round = round, Actor = member.Id, Outcome = outcome, Elapsed = (int)time
        };
        active.RemoveAt(index);
        rosterDirty = true;
        actor.Record.ObservationRadius = actor.Record.SpectatorRadius = 0;
        member.Queue?.Leave(member);
        try { actor.Inventory.CloseWindow(); }
        catch (Exception error) { Debug.LogException(error, actor); }
        try
        {
            member.Result.Kit = settlement.Capture(actor.Inventory.Role,
                outcome != RaidOutcome.Extracted, out member.Exports);
        }
        catch (Exception error)
        {
            // 无效快照不冒充空背包。接收端按结算失败恢复个人档案。
            Debug.LogException(error, actor);
        }
        if (outcome is RaidOutcome.Dead or RaidOutcome.Abandoned) map.World.ResolveLoot(actor);
        member.Actor = null;
        try { Settled?.Invoke(member); }
        catch (Exception error) { Debug.LogException(error, map); }
        finally
        {
            if (outcome != RaidOutcome.Dead) map.World.Remove(actor);
        }
    }

    internal void Advance()
    {
        if (!started || Finished) return;
        double time = Elapsed;
        bool closed = time >= duration;
        foreach (var member in active) Locate(member, time, closed);
        foreach (var exit in exits) exit.Step(time, closed);
        for (int i = active.Count - 1; i >= 0; --i)
        {
            var outcome = Outcome(active[i], closed);
            if (outcome != RaidOutcome.None) Resolve(i, outcome, time);
        }
        Finished = active.Count == 0;
        if (rosterDirty) RefreshViewers();
        if (time < nextUpdate) return;
        nextUpdate = time + .2;
        for (int i = 0; i < exits.Length; i++) routes[i] = exits[i].Snapshot(time);
        foreach (var member in active) Publish(member, time);
        foreach (var viewer in viewers) Publish(viewer, time);
    }

    // 同一轮共用班次和物资点快照，只有本人读秒和附近搜索资格需要逐人计算。
    private void Publish(RaidParticipant member, double time)
    {
        var status = new RaidStatus
        {
            Remaining = (float)Math.Max(0, duration - time), Point = -1,
            Watching = member.Watching, CanWatch = member.CanWatch,
            Exits = routes, Loot = ground.LootAvailability,
            Searchable = member.Playing && member.Actor.Inventory.HasNearbyLoot
        };
        member.Queue?.Describe(member, time, ref status);
        try { Status?.Invoke(member.Id, status); }
        catch (Exception error) { Debug.LogException(error, map); }
    }

    internal void Clear()
    {
        foreach (var exit in exits) exit.Clear();
        active.Clear();
        viewers.Clear();
        players.Clear();
    }
}
