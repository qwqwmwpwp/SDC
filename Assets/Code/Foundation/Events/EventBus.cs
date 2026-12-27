using System;
using System.Collections.Generic;
using UnityEngine;
using Entry = SDC.Events.EventSubscriptionStore.Entry;

namespace SDC.Events
{
    // 仅在本机主线程同步派发。业务模块自行定义频道、载荷和来源。
    public sealed class EventBus
    {
        public static readonly object AnySource = new(); // 订阅该来源可接收同频道所有来源的通知。
        public static EventBus Global { get; } = new();
        private static int mainThreadId = Environment.CurrentManagedThreadId;
        private readonly EventSubscriptionStore subscriptions = new();

        // 关闭域重载时，进入运行模式仍需清除上一局订阅并重新确定主线程。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetGlobalOnSubsystemRegistration()
        {
            mainThreadId = Environment.CurrentManagedThreadId;
            Global.subscriptions.Clear();
        }

        // 按来源订阅无参事件。
        public EventSubscription Subscribe(string channel, object source, object listener, Action callback) =>
            Add(channel, source, listener, null, callback);

        // 订阅单参事件，发布方和接收方使用相同的声明类型。
        public EventSubscription Subscribe<T>(string channel, object source, object listener, Action<T> callback) =>
            Add(channel, source, listener, typeof(T), callback);

        // 对只能有一个执行者的命令，拒绝同一来源的重复绑定。通配监听独立于具体来源。
        public EventSubscription SubscribeExclusive(string channel, object source, object listener, Action callback) =>
            Add(channel, source, listener, null, callback, true);

        // 为指定来源绑定唯一的单参命令执行者。
        public EventSubscription SubscribeExclusive<T>(string channel, object source, object listener, Action<T> callback) =>
            Add(channel, source, listener, typeof(T), callback, true);

        // 检查输入并为本次订阅分配独立句柄。
        private EventSubscription Add(string channel, object source, object listener, Type payloadType,
            Delegate callback, bool exclusive = false)
        {
            if (!CanUse(channel, nameof(Subscribe))) return default;
            if (callback == null)
            {
                Debug.LogWarning($"[EventBus] 频道 {channel} 的回调为空，已忽略订阅。");
                return default;
            }
            return new EventSubscription(this, subscriptions.Add(channel, source, listener, payloadType, callback, exclusive));
        }

        // 发布无参事件。
        public void Publish(string channel, object source) => Dispatch<object>(channel, source, null, null);

        // 以实际声明的泛型传递载荷，值类型无需装箱。
        public void Publish<T>(string channel, object source, T arg) => Dispatch(channel, source, typeof(T), arg);

        // 先通知指定来源，再通知通配来源。两组数量同时截取，避免本轮回调新增的通配订阅收到旧消息。
        private void Dispatch<T>(string channel, object source, Type payloadType, T arg)
        {
            if (!CanUse(channel, nameof(Publish))) return;
            var specific = subscriptions.Find(channel, source);
            var any = ReferenceEquals(source, AnySource) ? null : subscriptions.Find(channel, AnySource);
            if (specific == null && any == null) return;
            int anyCount = any?.Count ?? 0;
            subscriptions.BeginDispatch();
            try
            {
                Invoke(channel, specific, specific?.Count ?? 0, payloadType, arg);
                Invoke(channel, any, anyCount, payloadType, arg);
            }
            finally
            {
                subscriptions.EndDispatch();
            }
        }

        // 单个订阅签名错误或回调抛出异常时，仍继续通知后续监听者。
        private void Invoke<T>(string channel, List<Entry> list, int count, Type payloadType, T arg)
        {
            for (int i = 0; i < count; ++i)
            {
                var entry = list[i];
                if (!subscriptions.CanDeliver(entry)) continue;
                if (entry.PayloadType != payloadType)
                {
                    Debug.LogWarning($"[EventBus] 频道 {channel} 发布 {payloadType?.Name ?? "无参"}，" +
                        $"订阅要求 {entry.PayloadType?.Name ?? "无参"}，已跳过。");
                    continue;
                }
                try
                {
                    if (payloadType == null) ((Action)entry.Callback)();
                    else ((Action<T>)entry.Callback)(arg);
                }
                catch (Exception exception)
                {
                    Debug.LogException(new InvalidOperationException($"[EventBus] 频道 {channel} 回调失败。", exception));
                }
            }
        }

        // 释放指定订阅，允许在回调中退订。
        public bool Unsubscribe(int handle) => OnMainThread(nameof(Unsubscribe)) && subscriptions.Remove(handle);

        // 检查句柄及关联宿主。
        public bool IsAliveHandle(int handle) => OnMainThread(nameof(IsAliveHandle)) && subscriptions.IsAlive(handle);

        // 发布和订阅都需要有效频道。
        private static bool CanUse(string channel, string api)
        {
            if (!string.IsNullOrEmpty(channel)) return OnMainThread(api);
            Debug.LogWarning($"[EventBus] {api} 收到空频道，已忽略。");
            return false;
        }

        // 避免后台线程访问 Unity 监听者或修改派发中的列表。
        private static bool OnMainThread(string api)
        {
            if (Environment.CurrentManagedThreadId == mainThreadId) return true;
            Debug.LogWarning($"[EventBus] {api} 只能在主线程调用，已忽略。");
            return false;
        }
    }

    // 订阅方在停用或结束会话时释放句柄。所有副本共享同一条订阅的有效期。
    public readonly struct EventSubscription : IDisposable
    {
        private readonly EventBus hub;
        private readonly int handle;

        // 将订阅编号绑定到产生它的总线。
        internal EventSubscription(EventBus hub, int handle)
        {
            this.hub = hub;
            this.handle = handle;
        }

        public bool IsAlive => hub != null && hub.IsAliveHandle(handle);

        // 默认句柄和已经释放的句柄都可以安全地重复释放。
        public void Dispose() => hub?.Unsubscribe(handle);
    }
}
