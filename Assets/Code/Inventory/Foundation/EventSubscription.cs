using System;

namespace RPG4.Backpack.Core
{
    /// <summary>订阅方持有的退订句柄。结束监听时应调用 <see cref="Dispose"/> 以释放总线持有的回调，默认句柄可安全释放。</summary>
    public readonly struct EventSubscription : IDisposable
    {
        private readonly EventBus hub;
        private readonly int handle;

        /// <summary>由 <see cref="EventBus"/> 内部构造，业务代码不直接调用。</summary>
        public EventSubscription(EventBus hub, int handle)
        {
            this.hub = hub;
            this.handle = handle;
        }

        public bool IsAlive => hub != null && handle > 0 && hub.IsAliveHandle(handle); // 句柄是否指向一条仍生效的订阅。

        /// <summary>按句柄退订，重复释放时安全返回。</summary>
        public void Dispose()
        {
            if (hub == null || handle <= 0) return;

            hub.Unsubscribe(handle);
        }

        /// <summary>调试文本：句柄号；未订阅时输出 (none)。</summary>
        public override string ToString()
        {
            return handle > 0 ? $"(handle {handle})" : "(none)";
        }
    }
}
