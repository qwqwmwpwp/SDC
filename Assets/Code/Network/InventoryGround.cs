using System.Collections.Generic;
using RPG4.LoadoutTemplate;
using UnityEngine;
using UnityEngine.SceneManagement;

// 主机为同一处掉落保留一份可写格子，窗口只引用它。最后一人离开时只回收空格。
internal sealed class InventoryGround
{
    private static readonly List<InventoryGround> sources = new();
    private readonly Scene scene;
    private readonly Vector3 position;
    private int viewers;
    internal readonly LootSource Source = LootSource.CreateGround();

    private InventoryGround(Player player)
    {
        scene = player.gameObject.scene;
        position = player.InteractionPosition;
    }

    internal static InventoryGround Acquire(Player player, float range, InventoryGround current)
    {
        InventoryGround nearest = null;
        float distance = range * range;
        foreach (var source in sources)
        {
            if (source.scene != player.gameObject.scene) continue;
            float sqr = (source.position - player.InteractionPosition).sqrMagnitude;
            if (sqr > distance) continue;
            nearest = source;
            distance = sqr;
        }
        if (nearest == null)
        {
            nearest = new InventoryGround(player);
            sources.Add(nearest);
        }
        if (nearest != current) nearest.viewers++;
        return nearest;
    }

    internal bool InReach(Player player, float range) => player.gameObject.scene == scene &&
        (player.InteractionPosition - position).sqrMagnitude <= range * range;

    internal void Release()
    {
        if (--viewers == 0 && Source.IsEmpty) sources.Remove(this);
    }

    internal static void Clear() => sources.Clear();
}
