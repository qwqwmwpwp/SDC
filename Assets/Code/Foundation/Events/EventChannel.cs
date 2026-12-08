namespace SDC.Foundation.Events
{
    // 以对象身份区分频道，以泛型约束发布者和订阅者使用同一种载荷。
    public sealed class EventChannel<T> { }

    // 为只关心发生时机的通知提供无参频道。
    public sealed class EventChannel
    {
        internal readonly EventChannel<byte> Signal = new EventChannel<byte>();
    }
}
