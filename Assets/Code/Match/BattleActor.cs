using RPG4.LoadoutTemplate;
using UnityEngine;

// 由战场持有。休眠期间不保留角色、刚体、输入、动画或网络连接。
internal sealed class BattleActor
{
    internal readonly uint Id;
    internal readonly int BotIndex, Faction;
    internal readonly byte Model;
    internal readonly bool Authoritative;
    internal readonly BattleLife Life;
    internal readonly BattleLoadout Loadout;
    internal bool LootResolved;
    internal Vector3 Position, Velocity;
    internal float Yaw;
    internal int Waypoint;
    internal float WalkSpeed;
    internal PatrolJourney Journey;
    internal float ObservationRadius;
    internal float SpectatorRadius;
    internal float RequiredView => Mathf.Max(ObservationRadius, SpectatorRadius);

    internal BattleActor(uint id, int bot, int faction, byte model, Vector3 position, float yaw,
        float health, bool authority, LoadoutKit kit = null)
    {
        Id = id;
        Authoritative = authority;
        BotIndex = bot;
        Faction = faction;
        Model = model;
        Position = position;
        Yaw = yaw;
        Life = new BattleLife(health);
        if (authority) Loadout = new BattleLoadout(kit);
    }

    internal void Locate(double now)
    {
        if (Journey != null) Journey.Sample(now, out Position, out Yaw, out Waypoint, out Velocity);
    }
}

// 激活时生命组件直接使用这份数据。复建实例不补血，也不重放击中事件。
internal sealed class BattleLife
{
    internal float Health;
    internal ControlState Control;
    internal readonly float[] Damage = new float[(int)HitRegion.Abdomen + 1];
    internal Vector3 DeathDirection;
    internal bool Dead => Health <= 0f;

    internal BattleLife(float health) => Health = health;
}

// 击倒、起身和硬直的阶段由战场维护，单机和房间共用。只有交接才推进版本。
internal struct ControlState
{
    public uint Version, Sequence;
    public BodyStage Stage;
    public bool Stagger, Dead, FaceDown, Low;
    public float Elapsed, Duration;
    public bool Full => Stage != BodyStage.Standing || Dead;
    public bool Blocked => Full || Stagger;

    internal void Commit(in BodyProgress progress, CapsuleDemand capsule, bool stagger)
    {
        if (Dead) return;
        bool low = capsule == CapsuleDemand.Lower || capsule == CapsuleDemand.Keep && Low;
        Elapsed = progress.Elapsed;
        if (Stage == progress.Stage && Sequence == progress.Sequence && Stagger == stagger && Low == low)
            return;

        Version++;
        Stage = progress.Stage;
        Sequence = progress.Sequence;
        Stagger = stagger;
        FaceDown = progress.FaceDown;
        Low = low;
        Duration = progress.Duration;
    }
}
