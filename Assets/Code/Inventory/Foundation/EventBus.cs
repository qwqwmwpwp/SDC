using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Entry = RPG4.Backpack.Core.EventSubscriptionStore.Entry;

namespace RPG4.Backpack.Core
{
    /// <summary>按频道与来源同步派发事件，并隔离每个回调的异常。</summary>
    /// <remarks>总线用弱引用检查监听者是否存活，同时强持有回调委托。实例方法或闭包可保留监听者，订阅方应在结束监听时释放句柄。</remarks>
    public sealed class EventBus
    {
        // 通配来源哨兵

        /// <summary>通配来源哨兵：仅用于让日志里的来源显示为可读文本。</summary>
        private sealed class AnySourceSentinel
        {
            /// <inheritdoc/>
            public override string ToString()
            {
                return "EventBus.AnySource";
            }
        }

        public static readonly object AnySource = new AnySourceSentinel(); // 通配来源：Subscribe 时用它作 source，可接收该频道任意来源的消息。

        // 全局实例

        private readonly EventSubscriptionStore subscriptions = new EventSubscriptionStore();
        private static EventBus global;
        private static int mainThreadId = -1; // 首次调用时锁定的主线程 id

        /// <summary>取得当前运行期共享的事件总线。</summary>
        public static EventBus Global
        {
            get
            {
                if (global == null)
                {
                    global = new EventBus();
                }

                return global;
            }
        }

        /// <summary>关闭 Domain Reload 时静态字段不会重置，此处显式复位，避免上一局游戏的订阅残留。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetGlobalOnSubsystemRegistration()
        {
            global = null;
        }

        /// <summary>订阅无参消息。</summary>
        public EventSubscription Subscribe(string channel, object source, object listener, Action callback)
        {
            return Add(channel, source, listener, Array.Empty<Type>(), callback);
        }

        /// <summary>订阅 1 参消息（载荷类型必须与频道注释中的签名一致）。</summary>
        public EventSubscription Subscribe<T1>(string channel, object source, object listener, Action<T1> callback)
        {
            return Add(channel, source, listener, new[] { typeof(T1) }, callback);
        }

        // 发布（同步派发）

        /// <summary>先向给定来源（含 null）派发，再向通配来源派发。来源本身为通配时仅派发一轮。</summary>
        public void Publish(string channel, object source)
        {
            if (!CanDispatch(channel, nameof(Publish))) return;

            subscriptions.BeginDispatch();
            try
            {
                PublishZero(channel, source);
                if (!ReferenceEquals(source, AnySource)) PublishZero(channel, AnySource);
            }
            finally
            {
                subscriptions.EndDispatch();
            }

            subscriptions.CompactIfIdle();
        }

        /// <summary>发布 1 参消息。</summary>
        public void Publish<T1>(string channel, object source, T1 arg1)
        {
            if (!CanDispatch(channel, nameof(Publish))) return;

            subscriptions.BeginDispatch();
            try
            {
                PublishOne(channel, source, arg1);
                if (!ReferenceEquals(source, AnySource)) PublishOne(channel, AnySource, arg1);
            }
            finally
            {
                subscriptions.EndDispatch();
            }

            subscriptions.CompactIfIdle();
        }

        // 退订

        /// <summary>按句柄退订（<see cref="EventSubscription.Dispose"/> 走这里）。已失效返回 <c>false</c>。</summary>
        public bool Unsubscribe(int handle)
        {
            Entry entry = subscriptions.FindByHandle(handle);
            if (entry == null) return false;

            LogDebug(() => $"[EventBus] 退订 #{handle} | 频道={entry.Channel}");
            subscriptions.MarkRemoved(entry);
            subscriptions.CompactIfIdle();
            return true;
        }

        /// <summary>句柄是否仍指向有效订阅（供 <see cref="EventSubscription.IsAlive"/> 使用）。</summary>
        public bool IsAliveHandle(int handle)
        {
            return subscriptions.FindByHandle(handle) != null;
        }

        /// <summary>校验订阅参数并返回释放句柄，省略监听者时跳过派发时的存活检查。</summary>
        private EventSubscription Add(string channel, object source, object listener, Type[] signature, Delegate callback)
        {
            if (!ValidateChannel(channel, nameof(Subscribe)) || !ValidateMainThread(nameof(Subscribe))) return default;
            if (callback == null)
            {
                LogWarn(() => $"[EventBus] Subscribe 回调为 null，已忽略 | 频道={channel}");
                return default;
            }

            if (listener == null)
            {
                LogWarn(() => $"[EventBus] Subscribe 未传 listener：该订阅为常驻强订阅，宿主销毁后不会自动解绑 | 频道={channel}");
            }

            int handle = subscriptions.Add(channel, source, listener, signature, callback);
            LogDebug(() => $"[EventBus] 订阅 #{handle} | 频道={channel} | 来源={(source == null ? "(null)" : source.ToString())} | 参数个数={signature.Length}");
            return new EventSubscription(this, handle);
        }

        // 内部：派发（含弱引用惰性剔除 + 签名校验 + 异常隔离）

        /// <summary>向指定来源派发无参消息；按快照计数遍历，派发期间新增的订阅不参与本轮。</summary>
        private void PublishZero(string channel, object source)
        {
            IReadOnlyList<Entry> list = subscriptions.FindBySource(channel, source);
            if (list == null) return;

            int count = list.Count; // 快照计数：派发期间新增的订阅不参与本轮
            for (int i = 0; i < count; i++)
            {
                Entry entry = list[i];
                if (!subscriptions.CanDeliver(entry)) continue;

                if (entry.Signature.Length != 0)
                {
                    WarnSignatureMismatch(channel, entry, 0, "无参");
                    continue;
                }

                if (entry.Callback is Action action)
                {
                    InvokeSafely(channel, entry, action);
                }
            }
        }

        /// <summary>向指定来源派发 1 参消息；按快照计数遍历，派发期间新增的订阅不参与本轮。</summary>
        private void PublishOne<T1>(string channel, object source, T1 arg1)
        {
            IReadOnlyList<Entry> list = subscriptions.FindBySource(channel, source);
            if (list == null) return;

            int count = list.Count;
            for (int i = 0; i < count; i++)
            {
                Entry entry = list[i];
                if (!subscriptions.CanDeliver(entry)) continue;

                if (entry.Signature.Length != 1 || entry.Signature[0] != typeof(T1))
                {
                    WarnSignatureMismatch(channel, entry, 1, typeof(T1).Name);
                    continue;
                }

                if (entry.Callback is Action<T1> action)
                {
                    InvokeSafely(channel, entry, action, arg1);
                }
            }
        }

        /// <summary>派发前守卫：频道键非空且处于主线程。</summary>
        private static bool CanDispatch(string channel, string api)
        {
            return ValidateChannel(channel, api) && ValidateMainThread(api);
        }

        /// <summary>频道键非空即通过；为空时记 <c>Warn</c> 并拒绝该次调用。</summary>
        private static bool ValidateChannel(string channel, string api)
        {
            if (!string.IsNullOrEmpty(channel)) return true;

            LogWarn(() => $"[EventBus] {api} 收到空频道键，已忽略：键必须取自 InvChannels / CmdChannels / UiChannels");
            return false;
        }

        /// <summary>首次调用时锁定主线程 id；非主线程记 <c>Warn</c> 并拒绝该次调用。</summary>
        private static bool ValidateMainThread(string api)
        {
            if (mainThreadId < 0) mainThreadId = Thread.CurrentThread.ManagedThreadId;
            if (Thread.CurrentThread.ManagedThreadId == mainThreadId) return true;

            LogWarn(() => $"[EventBus] {api} 在非主线程调用，已忽略（源 GMP_VERIFY_GAME_THREAD）");
            return false;
        }

        // 内部：回调执行与日志（BackpackLog 惰性重载，避免热点拼字符串）

        /// <summary>执行无参回调并隔离异常，单个订阅抛错不影响其余派发。</summary>
        private static void InvokeSafely(string channel, Entry entry, Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                ReportCallbackException(channel, entry, exception);
            }
        }

        /// <summary>执行 1 参回调并隔离异常，单个订阅抛错不影响其余派发。</summary>
        private static void InvokeSafely<T1>(string channel, Entry entry, Action<T1> action, T1 arg1)
        {
            try
            {
                action(arg1);
            }
            catch (Exception exception)
            {
                ReportCallbackException(channel, entry, exception);
            }
        }

        /// <summary>记录被隔离的回调异常：先记宿主信息，再记完整异常。</summary>
        private static void ReportCallbackException(string channel, Entry entry, Exception exception)
        {
            LogWarnError(channel, entry);
            BackpackLog.Error(LogModule.Inventory, exception);
        }

        /// <summary>记录回调异常所属频道与回调宿主类型。</summary>
        private static void LogWarnError(string channel, Entry entry)
        {
            BackpackLog.Error(LogModule.Inventory,
                () => $"[EventBus] 回调抛出异常，已隔离并继续派发 | 频道={channel} | 回调宿主={DescribeCallback(entry)}");
        }

        /// <summary>取回调声明类型名，缺失时返回 (unknown)。</summary>
        private static string DescribeCallback(Entry entry)
        {
            Type declaring = entry.Callback?.Method?.DeclaringType;
            return declaring != null ? declaring.Name : "(unknown)";
        }

        /// <summary>载荷签名不匹配的告警：分别打印发布的参数个数与订阅签名。</summary>
        private static void WarnSignatureMismatch(string channel, Entry entry, int publishArity, string publishTypes)
        {
            LogWarn(() => $"[EventBus] 载荷签名不匹配，已跳过 | 频道={channel} | 发布 {publishArity} 参 ({publishTypes}) | 订阅 {entry.Signature.Length} 参 ({DescribeSignature(entry.Signature)})");
        }

        /// <summary>把载荷类型数组描述为可读文本；空数组为「无参」。</summary>
        private static string DescribeSignature(Type[] signature)
        {
            if (signature == null || signature.Length == 0) return "无参";

            string result = signature[0].Name;
            for (int i = 1; i < signature.Length; i++)
            {
                result += ", " + signature[i].Name;
            }

            return result;
        }

        /// <summary>以 <c>Warn</c> 级别写入事件总线日志。</summary>
        private static void LogWarn(Func<string> message)
        {
            BackpackLog.Warn(LogModule.Inventory, message);
        }

        /// <summary>先判 Debug 开关再写日志，避免热点白拼字符串。</summary>
        private static void LogDebug(Func<string> message)
        {
            if (!BackpackLog.IsEnabled(LogModule.Inventory, LogLevel.Debug)) return;

            BackpackLog.Debug(LogModule.Inventory, message);
        }
    }
}
