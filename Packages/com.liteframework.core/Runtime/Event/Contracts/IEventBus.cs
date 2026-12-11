using System;

namespace LiteFramework.Core.Event
{
    public delegate void EventHandler<T>(in T message);

    /// <summary>
    /// 按事件类型注册订阅并发布事件。
    /// </summary>
    public interface IEventBus : IDisposable
    {
        IDisposable Subscribe<T>(EventHandler<T> handler);
        void Publish<T>(in T message);
    }
}
