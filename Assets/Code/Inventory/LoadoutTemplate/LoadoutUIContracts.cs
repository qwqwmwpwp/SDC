using System.Collections.Generic;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    public enum CellFeedback { Normal = 0, Hovered = 1, Allowed = 2, Blocked = 3 }

    public readonly struct PlacementPreview
    {
        public PlacementPreview(bool allowed, Vector2Int origin, Vector2Int size)
        { Allowed = allowed; Origin = origin; Size = size; }
        public bool Allowed { get; }
        public Vector2Int Origin { get; }
        public Vector2Int Size { get; }
    }

    // 一个角色槽位中发生变化的显示数据，空字段表示该部分未更新。
    public readonly struct LoadoutRoleBinding
    {
        public readonly LoadoutSlotId SlotId;
        public readonly ContainerDisplaySnapshot Item, Storage;
        // 将数据端的临时快照转成只读显示投影。
        internal LoadoutRoleBinding(LoadoutSlotId slot, ContainerSnapshot item, ContainerSnapshot storage, ulong[] reserved)
        {
            SlotId = slot;
            Item = ContainerDisplaySnapshot.Capture(item, reserved);
            Storage = ContainerDisplaySnapshot.Capture(storage, reserved);
        }
    }

    // 描述一个战利品分区及其可选的容器本体。
    public sealed class LootSectionSnapshot
    {
        // 在角色侧冻结分区的网格与本体数据。
        public LootSectionSnapshot(LootSectionKind kind, ContainerSnapshot grid, ContainerSnapshot body = null)
        {
            Kind = kind;
            Grid = ContainerDisplaySnapshot.Capture(grid);
            Body = ContainerDisplaySnapshot.Capture(body);
        }

        public LootSectionKind Kind { get; }
        public ContainerDisplaySnapshot Grid { get; }
        public ContainerDisplaySnapshot Body { get; }
    }

    // 会话为空表示关闭。打开时推送首份完整数据，之后仅推送变化部分。
    public sealed class LoadoutWindowState
    {
        public readonly LoadoutWindowSession Session;
        public readonly IReadOnlyList<LoadoutRoleBinding> Slots;
        public readonly bool HasLoot;
        public readonly IReadOnlyList<LootSectionSnapshot> Loot;
        public readonly LootPage Page;

        // 固定本批显示更新，供窗口在消息回调中应用。
        internal LoadoutWindowState(LoadoutWindowSession session, List<LoadoutRoleBinding> slots,
            bool hasLoot, List<LootSectionSnapshot> loot, LootPage page)
        {
            Session = session;
            Slots = slots?.AsReadOnly();
            HasLoot = hasLoot;
            Loot = loot?.AsReadOnly();
            Page = page;
        }
    }
}
