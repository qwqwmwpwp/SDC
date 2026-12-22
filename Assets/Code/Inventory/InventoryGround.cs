using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using UnityEngine;

// 同一战场内共享掉落格，空格在最后一人离开时回收，剩余物品随战场释放。
internal sealed class InventoryGround
{
    private readonly List<Pile> piles = new();

    // 角色只持有当前访问的掉落点，所有观察者共享同一个可写来源。
    internal sealed class Pile
    {
        internal readonly Vector3 Position;
        internal readonly LootSource Source = LootSource.CreateGround();
        internal int Viewers;

        internal Pile(Vector3 position) => Position = position;
    }

    // 选择范围内的最近来源，仍在同一处时不重复计数。
    internal Pile Acquire(Vector3 position, float range, Pile current)
    {
        Pile nearest = null;
        float distance = range * range;
        foreach (var pile in piles)
        {
            float sqr = (pile.Position - position).sqrMagnitude;
            if (sqr > distance) continue;
            nearest = pile;
            distance = sqr;
        }
        if (nearest == null)
        {
            nearest = new Pile(position);
            piles.Add(nearest);
        }
        if (nearest != current) nearest.Viewers++;
        return nearest;
    }

    // 仍有物品的掉落点可供后来者拾取。
    internal void Release(Pile pile)
    {
        if (--pile.Viewers == 0 && pile.Source.IsEmpty) piles.Remove(pile);
    }

    internal void Clear() => piles.Clear();
}
