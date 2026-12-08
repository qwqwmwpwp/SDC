using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace RPG4.Backpack.Core
{
    /// <summary>维护事件订阅的来源索引和句柄索引，在最外层派发结束后回收失效条目。</summary>
    internal sealed class EventSubscriptionStore
    {
        /// <summary>订阅表键：频道键 + 来源对象，来源按引用相等比较。</summary>
        private readonly struct ChannelKey : IEquatable<ChannelKey>
        {
            public readonly string Channel;
            public readonly object Source;

            /// <summary>按频道键与来源创建键。</summary>
            public ChannelKey(string channel, object source)
            {
                Channel = channel;
                Source = source;
            }

            /// <summary>按频道字符串和来源对象身份比较两个键。</summary>
            public bool Equals(ChannelKey other)
            {
                return ReferenceEquals(Source, other.Source)
                    && string.Equals(Channel, other.Channel, StringComparison.Ordinal);
            }

            /// <summary>判断对象是否为同一频道与来源的键。</summary>
            public override bool Equals(object obj)
            {
                return obj is ChannelKey other && Equals(other);
            }

            /// <summary>组合频道字符串和来源对象身份的哈希值。</summary>
            public override int GetHashCode()
            {
                unchecked
                {
                    int channelHash = StringComparer.Ordinal.GetHashCode(Channel ?? string.Empty);
                    return (channelHash * 397) ^ RuntimeHelpers.GetHashCode(Source);
                }
            }
        }

        /// <summary>保存单个订阅的回调、载荷签名和监听者存活标记。</summary>
        internal sealed class Entry
        {
            internal readonly int Handle;
            internal readonly string Channel;
            internal readonly WeakReference<object> Listener; // 仅用于派发时检查存活，null 表示跳过检查。
            internal readonly Type[] Signature;
            internal readonly Delegate Callback; // 强持有委托及其目标实例或闭包。
            internal bool Removed;

            /// <summary>记录订阅身份与回调，并为指定的监听者创建存活标记。</summary>
            internal Entry(int handle, string channel, object listener, Type[] signature, Delegate callback)
            {
                Handle = handle;
                Channel = channel;
                Listener = listener != null ? new WeakReference<object>(listener) : null;
                Signature = signature;
                Callback = callback;
            }
        }

        private readonly Dictionary<ChannelKey, List<Entry>> subscriptions = new Dictionary<ChannelKey, List<Entry>>(); // 频道键 + 来源 → 订阅列表
        private readonly Dictionary<int, Entry> handles = new Dictionary<int, Entry>();
        private int nextHandle = 1; // 句柄自增源，从 1 起（0 保留给 default(EventSubscription)）
        private int dispatchDepth; // 派发嵌套深度，归零后才允许压实集合
        private bool hasRemovedEntries; // 是否存在待压实的已移除条目

        /// <summary>将订阅追加到来源列表并登记句柄，保留同一来源内的订阅顺序。</summary>
        internal int Add(string channel, object source, object listener, Type[] signature, Delegate callback)
        {
            Entry entry = new Entry(nextHandle++, channel, listener, signature, callback);
            ChannelKey key = new ChannelKey(channel, source);
            if (!subscriptions.TryGetValue(key, out List<Entry> list))
            {
                list = new List<Entry>();
                subscriptions.Add(key, list);
            }

            list.Add(entry);
            handles.Add(entry.Handle, entry);
            return entry.Handle;
        }

        /// <summary>按句柄查找仍登记的条目，退订后即返回空值。</summary>
        internal Entry FindByHandle(int handle)
        {
            handles.TryGetValue(handle, out Entry entry);
            return entry;
        }

        /// <summary>返回指定频道和来源的订阅列表，供派发方在每轮开始时读取当前数量。</summary>
        internal IReadOnlyList<Entry> FindBySource(string channel, object source)
        {
            subscriptions.TryGetValue(new ChannelKey(channel, source), out List<Entry> list);
            return list;
        }

        /// <summary>增加派发深度，在同步回调和嵌套派发期间保留列表位置。</summary>
        internal void BeginDispatch()
        {
            dispatchDepth++;
        }

        /// <summary>在当前派发退出时归还其嵌套层级。</summary>
        internal void EndDispatch()
        {
            dispatchDepth--;
        }

        /// <summary>检查当前条目能否接收消息，遇到已回收或销毁的监听者时移除登记。</summary>
        internal bool CanDeliver(Entry entry)
        {
            if (entry.Removed) return false;
            if (IsListenerAlive(entry)) return true;

            MarkRemoved(entry);
            return false;
        }

        /// <summary>标记条目失效并从句柄表摘除；列表清理由压实阶段完成。</summary>
        internal void MarkRemoved(Entry entry)
        {
            if (entry.Removed) return;

            entry.Removed = true;
            hasRemovedEntries = true;
            handles.Remove(entry.Handle);
        }

        /// <summary>列表压实：只在派发栈归零后执行，避免派发中修改集合。</summary>
        internal void CompactIfIdle()
        {
            if (dispatchDepth > 0 || !hasRemovedEntries) return;

            hasRemovedEntries = false;
            List<ChannelKey> emptyKeys = null;

            foreach (KeyValuePair<ChannelKey, List<Entry>> pair in subscriptions)
            {
                List<Entry> list = pair.Value;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (list[i].Removed)
                    {
                        list.RemoveAt(i);
                    }
                }

                if (list.Count == 0)
                {
                    if (emptyKeys == null) emptyKeys = new List<ChannelKey>();
                    emptyKeys.Add(pair.Key);
                }
            }

            if (emptyKeys == null) return;

            for (int i = 0; i < emptyKeys.Count; i++)
            {
                subscriptions.Remove(emptyKeys[i]);
            }
        }

        /// <summary>检查弱引用目标及 Unity 对象的销毁状态，未指定监听者时始终通过。</summary>
        private static bool IsListenerAlive(Entry entry)
        {
            if (entry.Listener == null) return true; // 常驻强订阅
            if (!entry.Listener.TryGetTarget(out object target)) return false;

            // Unity 对象被 Destroy 后托管包装仍存在，必须用 Unity 的 == 重载判定。
            return !(target is UnityEngine.Object unityObject) || unityObject != null;
        }
    }
}
