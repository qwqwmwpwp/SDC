using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SDC.Foundation.Events
{
    // 在 Unity 主线程按频道和来源同步派发，每个实例维护自己的订阅。
    public sealed class EventBus
    {
        public static readonly object AnySource = new object(); // 仅供订阅所有来源。
        private static int mainThreadId;
        private static EventBus global;
        private readonly Dictionary<Route, Registration[]> routes = new Dictionary<Route, Registration[]>();

        public static EventBus Global
        {
            get
            {
                RequireMainThread();
                return global ??= new EventBus();
            }
        }

        // 在 Unity 主线程开始新运行期，关闭域重载时同样替换公共总线。
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetGlobal()
        {
            RecordMainThread();
            global = new EventBus();
        }

        // 编辑模式和运行模式均从 Unity 初始化入口取得主线程身份。
#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        private static void RecordMainThread() => mainThreadId = Thread.CurrentThread.ManagedThreadId;

        // 在访问订阅表或执行回调前阻止跨线程调用。
        private static void RequireMainThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThreadId)
                throw new InvalidOperationException("请在 Unity 主线程初始化后使用事件管线。");
        }

        // 订阅带载荷的通知；闭包可显式传入 Unity 宿主以检查销毁状态。
        public EventSubscription Subscribe<T>(EventChannel<T> channel, object source, Action<T> callback, Object owner = null)
        {
            RequireMainThread();
            if (channel == null) throw new ArgumentNullException(nameof(channel));
            if (callback == null) throw new ArgumentNullException(nameof(callback));
            var route = new Route(channel, source);
            var entry = new Registration(this, route, callback, owner ?? callback.Target as Object);
            // 仅在订阅变化时复制，正在派发的快照继续使用原数组。
            routes.TryGetValue(route, out Registration[] previous);
            var next = new Registration[(previous?.Length ?? 0) + 1];
            previous?.CopyTo(next, 0);
            next[next.Length - 1] = entry;
            routes[route] = next;
            return new EventSubscription(entry);
        }

        // 订阅无参通知，保留原回调宿主以识别已销毁的组件。
        public EventSubscription Subscribe(EventChannel channel, object source, Action callback, Object owner = null)
        {
            if (channel == null) throw new ArgumentNullException(nameof(channel));
            if (callback == null) throw new ArgumentNullException(nameof(callback));
            return Subscribe(channel.Signal, source, _ => callback(), owner ?? callback.Target as Object);
        }

        // 固定两组接收范围后依次派发；嵌套发布独立读取当时的最新订阅。
        public void Publish<T>(EventChannel<T> channel, object source, T payload)
        {
            RequireMainThread();
            if (channel == null) throw new ArgumentNullException(nameof(channel));
            if (ReferenceEquals(source, AnySource))
                throw new ArgumentException("通配来源仅供订阅，请使用实际来源发布。", nameof(source));
            routes.TryGetValue(new Route(channel, source), out Registration[] specific);
            routes.TryGetValue(new Route(channel, AnySource), out Registration[] all);
            Dispatch(specific, payload);
            Dispatch(all, payload);
        }

        // 在无参频道发布一次通知。
        public void Publish(EventChannel channel, object source)
        {
            if (channel == null) throw new ArgumentNullException(nameof(channel));
            Publish(channel.Signal, source, (byte)0);
        }

        // 跳过已退订或宿主已销毁的回调，单个监听者抛错后继续派发。
        private static void Dispatch<T>(Registration[] entries, T payload)
        {
            if (entries == null) return;
            foreach (Registration entry in entries)
            {
                if (!(entry.Callback is Action<T> callback)) continue;
                if (!ReferenceEquals(entry.Owner, null) && !entry.Owner)
                {
                    entry.Dispose();
                    continue;
                }
                try { callback(payload); }
                catch (Exception error) { Debug.LogException(error, entry.Owner); }
            }
        }

        // 更新路由表，最后一位监听者退订时一并释放来源引用。
        private void Remove(Route route, Registration entry)
        {
            Registration[] current = routes[route];
            if (current.Length == 1)
            {
                routes.Remove(route);
                return;
            }
            int index = Array.IndexOf(current, entry);
            var next = new Registration[current.Length - 1];
            Array.Copy(current, next, index);
            Array.Copy(current, index + 1, next, index, next.Length - index);
            routes[route] = next;
        }

        // 以频道和来源的引用身份路由；同值的两个来源对象可以分别订阅。
        private readonly struct Route : IEquatable<Route>
        {
            private readonly object channel;
            private readonly object source;

            // 记录本次路由的两个身份。
            internal Route(object channel, object source) { this.channel = channel; this.source = source; }

            // 逐一比较频道和来源引用。
            public bool Equals(Route other) => ReferenceEquals(channel, other.channel) && ReferenceEquals(source, other.source);

            // 按相同的身份规则比较装箱路由。
            public override bool Equals(object obj) => obj is Route other && Equals(other);

            // 使用身份哈希，避免来源对象的业务相等规则影响寻址。
            public override int GetHashCode() => unchecked(RuntimeHelpers.GetHashCode(channel) * 397 ^
                (source == null ? 0 : RuntimeHelpers.GetHashCode(source)));
        }

        // 记录一项可立即失效的订阅，正在遍历的快照也能观察到退订。
        private sealed class Registration : IDisposable
        {
            private EventBus bus;
            private Route route;
            internal Delegate Callback { get; private set; }
            internal Object Owner { get; private set; }

            // 关联总线、回调和可选的 Unity 生命周期宿主。
            internal Registration(EventBus bus, Route route, Delegate callback, Object owner)
            {
                this.bus = bus;
                this.route = route;
                Callback = callback;
                Owner = owner;
            }

            // 一次解绑并释放对来源和监听方的引用。
            public void Dispose()
            {
                RequireMainThread();
                if (bus == null) return;
                bus.Remove(route, this);
                Callback = null;
                Owner = null;
                route = default;
                bus = null;
            }
        }
    }
}
