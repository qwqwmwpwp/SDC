using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace SDC.Events
{
    // 按频道与来源保持订阅顺序，按句柄定位单条订阅。
    internal sealed class EventSubscriptionStore
    {
        // 频道按文本匹配，来源按引用匹配，避免不同角色或窗口因值相等而串收。
        internal readonly struct ChannelKey : IEquatable<ChannelKey>
        {
            private readonly string channel;
            private readonly object source;

            // 保留原始来源对象，允许指定空来源。
            internal ChannelKey(string channel, object source)
            {
                this.channel = channel;
                this.source = source;
            }

            // 忽略来源类型自己实现的值相等规则。
            public bool Equals(ChannelKey other) =>
                ReferenceEquals(source, other.source) && channel == other.channel;

            // 兼容通过对象进行的键比较。
            public override bool Equals(object obj) => obj is ChannelKey key && Equals(key);

            // 引用哈希在 Unity 对象被销毁后仍保持稳定。
            public override int GetHashCode() =>
                unchecked(channel.GetHashCode() * 397 ^ (source == null ? 0 : RuntimeHelpers.GetHashCode(source)));
        }

        // 弱引用用于检查宿主存活，委托仍会持有它的目标或闭包，业务端应按生命周期退订。
        internal sealed class Entry
        {
            internal readonly ChannelKey Key;
            internal readonly int Handle;
            internal readonly Type PayloadType; // 空值对应无参事件。
            internal readonly Delegate Callback;
            internal readonly bool Exclusive;
            internal bool Removed;
            private readonly WeakReference<object> listener;

            // 记录声明时的载荷类型，避免委托逆变影响签名检查。
            internal Entry(ChannelKey key, int handle, object listener, Type payloadType, Delegate callback, bool exclusive)
            {
                Key = key;
                Handle = handle;
                PayloadType = payloadType;
                Callback = callback;
                Exclusive = exclusive;
                if (listener != null) this.listener = new WeakReference<object>(listener);
            }

            // 未提供宿主时由订阅方手动释放，Unity 对象另行检查原生实例是否销毁。
            internal bool HasListener() => listener == null ||
                listener.TryGetTarget(out var target) && (!(target is UnityEngine.Object owner) || owner);
        }

        private readonly Dictionary<ChannelKey, List<Entry>> channels = new();
        private readonly Dictionary<int, Entry> handles = new();
        private readonly HashSet<ChannelKey> pending = new();
        private int nextHandle, dispatchDepth;

        // 进入新一局时释放旧回调，保留编号进度，旧句柄无法退订新监听者。
        internal void Clear()
        {
            channels.Clear();
            handles.Clear();
            pending.Clear();
        }

        // 追加订阅，派发过程中新增的条目仅参与后续发布。
        internal int Add(string channel, object source, object listener, Type payloadType, Delegate callback, bool exclusive)
        {
            var key = new ChannelKey(channel, source);
            if (channels.TryGetValue(key, out var list))
            {
                // 失效宿主不占用执行权。派发外剔除最后一项会释放该键，须重新取列表。
                for (int i = list.Count - 1; i >= 0; --i)
                {
                    var existing = list[i];
                    if ((exclusive || existing.Exclusive) && CanDeliver(existing))
                        throw new InvalidOperationException($"[EventBus] 频道 {channel} 的同一来源只能绑定一个执行者。");
                }
            }
            if (!channels.TryGetValue(key, out list))
                channels.Add(key, list = new List<Entry>());
            var entry = new Entry(key, checked(++nextHandle), listener, payloadType, callback, exclusive);
            handles.Add(entry.Handle, entry);
            list.Add(entry);
            return entry.Handle;
        }

        // 直接取已有列表，派发前只需记住当前长度。
        internal List<Entry> Find(string channel, object source) =>
            channels.TryGetValue(new ChannelKey(channel, source), out var list) ? list : null;

        // 查询句柄时也剔除已经销毁的监听者。
        internal bool IsAlive(int handle) => handles.TryGetValue(handle, out var entry) && CanDeliver(entry);

        // 回调可能已撤销稍后的订阅，轮到该条目时再判断。
        internal bool CanDeliver(Entry entry)
        {
            if (entry.Removed) return false;
            if (entry.HasListener()) return true;
            Remove(entry.Handle);
            return false;
        }

        // 句柄立即失效，派发期间保留原下标以允许嵌套发布。
        internal bool Remove(int handle)
        {
            if (!handles.TryGetValue(handle, out var entry)) return false;
            handles.Remove(handle);
            entry.Removed = true;
            if (dispatchDepth == 0) Compact(entry.Key);
            else pending.Add(entry.Key);
            return true;
        }

        // 同步回调可再次发布同一频道。
        internal void BeginDispatch() => ++dispatchDepth;

        // 仅最外层返回时整理发生过退订的列表。
        internal void EndDispatch()
        {
            if (--dispatchDepth != 0 || pending.Count == 0) return;
            foreach (var key in pending) Compact(key);
            pending.Clear();
        }

        // 保持剩余回调顺序，最后一个监听者退出后释放来源引用。
        private void Compact(ChannelKey key)
        {
            var list = channels[key];
            list.RemoveAll(entry => entry.Removed);
            if (list.Count == 0) channels.Remove(key);
        }
    }
}
