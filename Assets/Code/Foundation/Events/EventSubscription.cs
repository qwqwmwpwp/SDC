using System;

namespace SDC.Events
{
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
