using System;
using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    // 窗口只持有当前会话，主机和本机玩家共用此请求入口。
    public interface ILoadoutConnection
    {
        bool CanOpen { get; }
        void Open(LocalLoadoutWindow window, string session);
        void Close(string session);
        void Submit(string session, LoadoutDropIntent intent);
        void CycleLoot(string session, string source, bool forward);
    }

    // 主机只公开当前页和可选来源数量。翻页带回旧来源编号，不能按客户端提供的坐标访问物资。
    public struct LootPage
    {
        public string Id, Label;
        public int Index, Count;
    }

    // 本机用会话引用定向分发拖放事件，网络只传编号。展示端不持有窗口控制器。
    public sealed class LoadoutWindowSession
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public bool IsActive { get; private set; } = true;
        internal LoadoutWindowSession() { }
        internal void Close() => IsActive = false;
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

    // 会话为空表示关闭；打开时推送首份完整数据，之后仅推送变化部分。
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
