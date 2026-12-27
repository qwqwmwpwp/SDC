using System;
using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using UnityEngine;

[Serializable]
internal sealed class LootSpawn
{
    [Serializable]
    internal sealed class Entry
    {
        public LoadoutItemDefinition definition;
        [Min(1)] public int count = 1;
        [Range(0, 1)] public float chance = 1f;
        [Tooltip("仅枪械可填，生成时从该弹匣送一发入膛。")]
        public LoadoutItemDefinition magazine;
    }

    public Vector3 position;
    public string label;
    public Entry[] items = Array.Empty<Entry>();
}

// 主机和单机各持有本局唯一的地面清单。地图物资、尸体只能取走，普通地面还能放下物品。
internal sealed class InventoryGround
{
    private readonly List<Pile> piles = new();
    // 失败时只留独立的原物快照与原因，绝不把仍归角色的物品再注册成可拾取来源。
    private readonly Dictionary<uint, (Vector3 position, string reason, LoadoutSlotValue[] items)> failedDrops = new();
    internal byte[] LootAvailability { get; private set; } = Array.Empty<byte>();
    internal int Revision { get; private set; }

    internal sealed class Pile
    {
        internal readonly Vector3 Position;
        internal readonly LootSource Source;
        internal readonly string Label;
        internal int Viewers;

        internal Pile(Vector3 position, LootSource source, string label)
        {
            Position = position;
            Source = source;
            Label = label;
        }
    }

    internal void Populate(LootSpawn[] points, LoadoutCatalog catalog)
    {
        if (points == null) return;
        LootAvailability = new byte[points.Length];
        for (int index = 0; index < points.Length; index++)
        {
            var point = points[index];
            if (point?.items == null) continue;
            var items = new List<InventoryEntry>();
            foreach (var entry in point.items)
            {
                if (entry == null || entry.chance <= 0f ||
                    entry.chance < 1f && UnityEngine.Random.value >= entry.chance) continue;
                items.Add(MapLoot.CreateItem(catalog, entry.definition, entry.count, entry.magazine));
            }
            if (items.Count > 0)
                Add(new Pile(point.position, MapLoot.Pack(items),
                    string.IsNullOrWhiteSpace(point.label) ? "物资" : point.label), index);
        }
    }

    // 由战场在回收角色前调用一次。事务成功后，物品直接交给独立来源。
    internal bool DropCorpse(Player actor, out string error)
    {
        var role = actor ? actor.Inventory?.Role : null;
        if (role == null) { error = "缺少可移交的角色库存。"; return false; }
        var position = actor.InteractionPosition;
        var pile = new Pile(position, new LootSource(), actor.IsBot ? "敌兵遗物" : "玩家遗物");
        try
        {
            // 登记和订阅先完成。来源激活前查询始终视为空，库存提交的监听者不会看到移交空档。
            Add(pile);
            if (role.TryTransferCorpseLoot(pile.Source, out error)) return true;
        }
        catch (Exception exception)
        {
            // 提交后的通知失败不能触发第二次掉落或把已移交物品重新记为失败。
            if (pile.Source.IsActive) { Debug.LogException(exception); error = null; return true; }
            error = exception.Message;
        }
        finally
        {
            if (pile.Source.IsEmpty) piles.Remove(pile);
        }

        LoadoutSlotValue[] items = null;
        try
        {
            items = Array.FindAll(role.CaptureReplica(LoadoutAudience.Owner).Slots, s => s.Slot.Layout().Loot.HasValue);
        }
        catch (Exception exception) { error += " 保存战利品快照失败：" + exception.Message; }
        failedDrops[actor.ActorId] = (position, error, items);
        return false;
    }

    // 搜索提示与真正开包使用相同范围。这里只查可取物品，不创建空的丢弃点。
    internal bool HasLoot(Vector3 position, float range)
    {
        float limit = range * range;
        foreach (var pile in piles)
            if ((pile.Position - position).sqrMagnitude <= limit && !pile.Source.IsEmpty) return true;
        return false;
    }

    private void Add(Pile pile, int mapIndex = -1)
    {
        piles.Add(pile);
        if (pile.Source.IsActive) Revision++;
        bool empty = pile.Source.IsEmpty;
        if (mapIndex >= 0) LootAvailability[mapIndex] = (byte)(empty ? 0 : 1);
        // 只在可选来源发生增减时通知旁观者重新查找，普通格子变化由正在查看该来源的人接收。
        pile.Source.Changed += () =>
        {
            if (empty == pile.Source.IsEmpty) return;
            empty = !empty;
            if (mapIndex >= 0) LootAvailability[mapIndex] = (byte)(empty ? 0 : 1);
            if (empty && pile.Viewers == 0) piles.Remove(pile);
            Revision++;
        };
    }

    // 全部非空来源按距离排列。没有可写地面时附加一个空点，选择尸体也能切回地面丢包。
    internal void FindNearby(Vector3 position, float range, List<Pile> nearby)
    {
        nearby.Clear();
        Pile empty = null;
        bool writable = false;
        foreach (var pile in piles)
        {
            float distance = (pile.Position - position).sqrMagnitude;
            if (distance > range * range) continue;
            if (pile.Source.IsEmpty)
            {
                if (pile.Source.AccessPolicy == LootAccessPolicy.ReadWrite &&
                    (empty == null || distance < (empty.Position - position).sqrMagnitude)) empty = pile;
                continue;
            }
            writable |= pile.Source.AccessPolicy == LootAccessPolicy.ReadWrite;
            int index = nearby.Count;
            while (index > 0 && (nearby[index - 1].Position - position).sqrMagnitude > distance) index--;
            nearby.Insert(index, pile);
        }
        if (!writable)
        {
            if (empty == null)
            {
                empty = new Pile(position, LootSource.CreateGround(), "附近地面");
                Add(empty);
            }
            nearby.Add(empty);
        }
        foreach (var pile in nearby) pile.Viewers++;
    }

    internal void Release(Pile pile)
    {
        if (--pile.Viewers == 0 && pile.Source.IsEmpty && piles.Remove(pile)) Revision++;
    }

    internal void Clear()
    {
        piles.Clear();
        failedDrops.Clear();
        LootAvailability = Array.Empty<byte>();
    }
}
