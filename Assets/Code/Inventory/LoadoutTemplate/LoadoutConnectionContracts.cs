using System;
using System.Collections.Generic;

namespace RPG4.LoadoutTemplate
{
    // 本地窗口拥有会话身份；关闭后所有旧拖放请求立即失效。
    public sealed class LoadoutWindowSession
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public bool IsActive { get; private set; } = true;
        // 结束会话并废止它的操作编号。
        internal void Close() => IsActive = false;
    }

    // 一个角色槽位中发生变化的显示数据，空字段表示该部分未更新。
    public readonly struct LoadoutRoleBinding
    {
        public readonly LoadoutSlotId SlotId;
        public readonly ContainerDisplaySnapshot Item, Storage;
        // 将数据端的临时快照转成只读显示投影。
        internal LoadoutRoleBinding(LoadoutSlotId slot, ContainerSnapshot item, ContainerSnapshot storage)
        {
            SlotId = slot;
            Item = ContainerDisplaySnapshot.Capture(item);
            Storage = ContainerDisplaySnapshot.Capture(storage);
        }
    }

    // 会话为空表示关闭；打开时推送首份完整数据，之后仅推送变化部分。
    public sealed class LoadoutWindowState
    {
        public readonly LoadoutWindowSession Session;
        public readonly IReadOnlyList<LoadoutRoleBinding> Slots;
        public readonly bool HasLoot;
        public readonly IReadOnlyList<LootSectionSnapshot> Loot;

        // 固定本批显示更新，供窗口在消息回调中应用。
        internal LoadoutWindowState(LoadoutWindowSession session, List<LoadoutRoleBinding> slots,
            bool hasLoot, List<LootSectionSnapshot> loot)
        {
            Session = session;
            Slots = slots?.AsReadOnly();
            HasLoot = hasLoot;
            Loot = loot?.AsReadOnly();
        }
    }
}
