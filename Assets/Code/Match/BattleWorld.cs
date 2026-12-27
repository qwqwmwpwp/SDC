using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using RPG4.Backpack.Items;
using UnityEngine;
using UnityEngine.SceneManagement;

// 单机、房间设置和战场精度共用同一交互范围。网络额外的提前订阅距离由同步端决定。
internal static class BattleRange
{
    internal const int DefaultView = 150;

    // 任何一方都可能换枪。按本局整备目录的最长射程提前恢复精度，不等首发命中后才提频。
    internal static int CombatDistance(ItemManifestCatalog catalog)
    {
        float range = 100f;
        if (catalog)
            foreach (var item in catalog.Manifests)
                if (item && item.GetFragment<WeaponDefinitionFragment>() is { } weapon)
                    range = Mathf.Max(range, weapon.Range);
        return Mathf.CeilToInt(range) + 20;
    }

    internal static int ClampView(int distance, int minimum) =>
        Mathf.Clamp(distance, minimum, Mathf.Max(minimum, 500));
}

// 同步端跟随实例装卸，保留仍在订阅或回查中的角色。
internal interface IBattleReplication
{
    void Attach(Player actor);
    bool Retained(uint id);
    void Detach(uint id);
}

// 一场对局的权威记录。真实玩家保留运动实例，普通 AI 只在必要时借用场景中的实例。
internal sealed class BattleWorld
{
    private const double Interval = .2;
    private const float Margin = 5f;
    private readonly Battlefield map;
    private readonly IBattleReplication replication;
    private readonly InventoryGround ground = new();
    internal BattleRound Round { get; }
    private readonly List<BattleActor> humans = new();
    private readonly List<BattleActor> bots = new();
    private readonly float combatRadius;
    private readonly PhysicsScene scene;
    private readonly CapsuleCollider capsule;
    private readonly float defaultSpeed;
    private readonly bool allowSleep;
    private double next, last;

    internal BattleWorld(Battlefield map, Player enemy, float combatDistance,
        IBattleReplication replication)
    {
        this.map = map;
        Round = new BattleRound(map, ground);
        this.replication = replication;
        scene = map.gameObject.scene.GetPhysicsScene();
        if (enemy)
        {
            capsule = enemy.GetComponent<CapsuleCollider>();
            defaultSpeed = enemy.WalkSpeed;
            if (enemy.TryGetComponent(out EnemyInputPipeline ai))
            {
                allowSleep = enemy.SupportsPatrol;
                combatDistance = Mathf.Max(combatDistance, ai.SightRange + Margin);
            }
        }
        combatRadius = combatDistance;
    }

    internal void AddHuman(uint id, int faction, bool local, byte model, LoadoutKit kit, Vector3 feet, float yaw)
    {
        Round.Register(id, kit);
        var state = new BattleActor(id, -1, faction, model, feet, yaw, map.MaxHealth(false), true, kit);
        humans.Add(state);
        Materialize(state, local);
    }

    internal void AddBot(uint id, int index, Vector3 feet, float yaw)
    {
        var state = new BattleActor(id, index, 2, 0, feet, yaw, map.MaxHealth(true), true)
            { WalkSpeed = defaultSpeed };
        bots.Add(state);
        // 初始生成的远方巡逻兵不必先建一整套库存和刚体再拆掉。
        if (!allowSleep || Demand(feet, false) != Tier.Dormant || !Plan(state, Time.timeAsDouble))
            Materialize(state, false);
    }

    // 首批客户端确认库存前，场上角色和远处路线都保持在出生位置。
    internal void Start()
    {
        double now = Time.timeAsDouble;
        ground.Populate(map.loot, map.Catalog);
        Round.Start(now);
        foreach (var bot in bots) bot.Journey?.StartAt(now);
    }

    private Player Materialize(BattleActor state, bool local)
    {
        var actor = map.Create(state, local);
        actor.Inventory = new BattleInventory(actor, ground, state.Loadout);
        // 同机玩家直接向战场提交本帧候选，联机模块不参与创建或调用房主的射击规则。
        if (local && replication != null) actor.LocalShots = new HostShots(actor);
        map.Prepare(actor);
        replication?.Attach(actor);
        return actor;
    }

    internal void Remove(Player actor)
    {
        humans.Remove(actor.Record);
        replication?.Detach(actor.ActorId);
        map.Remove(actor);
    }

    // 掉落只尝试移交一次，失败资料由地面保留。复建尸体或下次调度不重新执行已提交的交易。
    internal void ResolveLoot(Player actor)
    {
        if (actor.Record.LootResolved) return;
        actor.Record.LootResolved = true;
        try
        {
            if (!ground.DropCorpse(actor, out string reason))
                Debug.LogError($"角色 {actor.ActorId} 的战利品未交付：{reason}", map);
        }
        catch (System.Exception error) { Debug.LogException(error, map); }
    }

    private bool Plan(BattleActor state, double now) =>
        PatrolJourney.TryCreate(state.Position, state.Yaw, state.Waypoint, map.Route(state.BotIndex),
            state.WalkSpeed, now, capsule, scene, out state.Journey);

    private enum Tier { Dormant, Patrol, Full }

    // 断线活人仍可受击。即使本人没有视图，跟随他的观察者也能看到范围内的巡逻兵。
    private Tier Demand(Vector3 feet, bool active)
    {
        float combat = combatRadius + (active ? Margin : 0f);
        float margin = active ? 2f * Margin : Margin;
        var result = Tier.Dormant;
        foreach (var person in humans)
        {
            float distance = (person.Position - feet).sqrMagnitude;
            if (distance <= combat * combat && Round.CountsForCombat(person)) return Tier.Full;
            float view = person.RequiredView;
            if (view > 0 && distance <= (view + margin) * (view + margin)) result = Tier.Patrol;
        }
        return result;
    }

    // 只在有人靠近路线时求当前里程。玩家站着不动时，沿路线走入范围的敌人同样会唤醒。
    private bool NearRoute(Bounds bounds)
    {
        foreach (var person in humans)
        {
            float radius = person.RequiredView;
            if (radius < combatRadius && Round.CountsForCombat(person)) radius = combatRadius;
            if (radius > 0f && bounds.SqrDistance(person.Position) <= (radius + Margin) * (radius + Margin))
                return true;
        }
        return false;
    }

    private void WakeIfNeeded(BattleActor state, double now)
    {
        var route = state.Journey;
        bool changed = route != null && !route.Matches(map.Route(state.BotIndex));
        if (route != null && !changed && !NearRoute(route.Bounds)) return;
        bool valid = route == null || route.Valid(now);
        state.Locate(now);
        var tier = Demand(state.Position, false);
        if (tier == Tier.Dormant && valid && (!changed || Plan(state, now))) return;
        state.Journey = null;
        var actor = Materialize(state, false);
        map.Activate(actor);
        if (!state.Life.Dead) actor.SetPatrolRate(tier != Tier.Full, 0f);
    }

    // 等待补入时只做预取。最终选点后，附近已预取的巡逻兵也要在下次采集时恢复感知。
    internal void PrepareObservation()
    {
        double now = Time.timeAsDouble;
        foreach (var bot in bots)
        {
            var actor = map.FindActive(bot.Id);
            if (!actor) WakeIfNeeded(bot, now);
            else if (!bot.Life.Dead && Demand(bot.Position, true) == Tier.Full)
                actor.SetPatrolRate(false, 0f);
        }
    }

    // 所有角色本帧动作、伤害与下一轮计划交付完成后，统一确定下一段运行精度。
    internal void Advance()
    {
        double now = Time.timeAsDouble;
        if (now < next) return;
        float step = last == 0 ? 0f : Mathf.Min((float)(now - last), .4f);
        last = now;
        next = now + Interval;
        foreach (var state in bots)
        {
            var actor = map.FindActive(state.Id);
            if (!actor)
            {
                WakeIfNeeded(state, now);
                continue;
            }
            if (!actor.isActiveAndEnabled) continue;
            var tier = Demand(state.Position, true);
            if (tier != Tier.Dormant || !actor.CanSuspend ||
                replication?.Retained(state.Id) == true ||
                !state.Life.Dead && (!allowSleep || !Plan(state, now)))
            {
                if (!state.Life.Dead) actor.SetPatrolRate(tier != Tier.Full, step);
                continue;
            }

            // 死亡只保存终点。先交还库存，再撤订和销毁；回查期内仍使用原来的实例。
            actor.Inventory.Suspend();
            replication?.Detach(state.Id);
            map.Remove(actor);
        }
    }

    internal void Clear()
    {
        humans.Clear();
        bots.Clear();
        ground.Clear();
    }
}
