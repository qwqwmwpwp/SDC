using System;

namespace SDC.Foundation.Events
{
    // 由监听方持有；复制出的句柄指向同一登记，默认句柄也可安全释放。
    public readonly struct EventSubscription : IDisposable
    {
        private readonly IDisposable registration;

        // 保存订阅登记，供监听方在结束监听时释放。
        internal EventSubscription(IDisposable registration) => this.registration = registration;

        // 从所属总线移除这次订阅。
        public void Dispose() => registration?.Dispose();
    }
}
