using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace RPG4.LoadoutTemplate
{
    // 窗口只持有当前会话，主机和本机玩家共用此请求入口。
    public interface ILoadoutConnection
    {
        bool CanOpen { get; }
        void Open(LocalLoadoutWindow window, string session);
        void Close(string session);
        void Submit(string session, LoadoutDropIntent intent);
    }

    // 视图和库存可以按任意顺序启用。按预制体地址配对，销毁角色时不持有它的引用。
    public sealed class LoadoutWindowRoute
    {
        private static ConditionalWeakTable<object, LoadoutWindowRoute> routes = new();
        internal LocalLoadoutWindow Window;
        public event Action<LoadoutWindowState> Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => routes = new();

        public static LoadoutWindowRoute For(object address) => routes.GetOrCreateValue(address);
        public void RequestOpen(bool open) => Window?.SetWindowOpen(open);
        public void RequestState() => Window?.SendFullState();

        // 界面异常不能中断角色退场或库存提交。
        internal void Publish(LoadoutWindowState state)
        {
            try { Changed?.Invoke(state); }
            catch (Exception exception) { Debug.LogException(exception); }
        }
    }

    // 拖放直接送回本次窗口，关闭后不再接收请求或迟到的回执。
    public sealed class LoadoutWindowSession
    {
        private LocalLoadoutWindow window;
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public bool IsActive => window != null;
        public event Action<int, LoadoutResultCode, string> Completed;

        internal LoadoutWindowSession(LocalLoadoutWindow window) => this.window = window;
        public void Submit(LoadoutDropIntent intent) => window?.SubmitDrop(this, intent);
        internal void Complete(int id, LoadoutResultCode code, string message) => Completed?.Invoke(id, code, message);
        internal void Close()
        {
            window = null;
            Completed = null;
        }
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
