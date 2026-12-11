// Responsibility: Provides IEventBus primitives for the LiteFramework core.
using System;
using LiteFramework.Core.Scope;

namespace LiteFramework.Core.Event
{
    /// <summary>值型信号委托（in 传递，零拷贝）。</summary>
    public delegate void SignalHandler<T>(in T signal) where T : struct;

    /// <summary>
    /// 轻量同步事件总线端口：引用型事实事件（隔离单订阅者异常）+ 值型信号（零拷贝，异常上抛）。
    /// </summary>
    public interface IEventBus : IDisposable
    {
        bool IsDisposed { get; }

        /// <summary>同步派发事实事件；按注册序执行，单订阅者异常记录日志不中断后续订阅者。</summary>
        void Publish<T>(T evt) where T : class;

        /// <summary>订阅事实事件；返回可释放的订阅句柄。</summary>
        IEventSubscription Subscribe<T>(Action<T> handler) where T : class;

        /// <summary>同步派发值型信号；按注册序执行，订阅者异常向调用方上抛。</summary>
        void PublishSignal<T>(in T signal) where T : struct;

        /// <summary>订阅值型信号；返回可释放的订阅句柄。</summary>
        IEventSubscription SubscribeSignal<T>(SignalHandler<T> handler) where T : struct;
    }

    /// <summary>订阅句柄：Dispose 注销；幂等。总线释放后 IsDisposed 亦为 true。</summary>
    public interface IEventSubscription : IDisposable
    {
        bool IsDisposed { get; }
    }

    /// <summary>作用域/订阅袋托管扩展：订阅句柄随作用域或页面关闭自动注销。</summary>
    public static class EventBusExtensions
    {
        public static IEventSubscription Subscribe<T>(this IEventBus bus, LifetimeScope scope, Action<T> handler)
            where T : class
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (scope == null) throw new ArgumentNullException(nameof(scope));
            return scope.Register(bus.Subscribe(handler));
        }

        public static IEventSubscription SubscribeSignal<T>(this IEventBus bus, LifetimeScope scope, SignalHandler<T> handler)
            where T : struct
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (scope == null) throw new ArgumentNullException(nameof(scope));
            return scope.Register(bus.SubscribeSignal(handler));
        }

        public static IEventSubscription Subscribe<T>(this IEventBus bus, SubscriptionBag bag, Action<T> handler)
            where T : class
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (bag == null) throw new ArgumentNullException(nameof(bag));
            IEventSubscription sub = bus.Subscribe(handler);
            bag.Add(sub);
            return sub;
        }

        public static IEventSubscription SubscribeSignal<T>(this IEventBus bus, SubscriptionBag bag, SignalHandler<T> handler)
            where T : struct
        {
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (bag == null) throw new ArgumentNullException(nameof(bag));
            IEventSubscription sub = bus.SubscribeSignal(handler);
            bag.Add(sub);
            return sub;
        }

        /// <summary>总线存在且未关闭时发布事实事件，供业务层收口生命周期期尾的发布守卫。</summary>
        public static void TryPublish<T>(this IEventBus bus, T evt) where T : class
        {
            if (bus != null && !bus.IsDisposed)
                bus.Publish(evt);
        }
    }

    internal interface IEventChannel
    {
        int SubscriberCount { get; }
        void Remove(Delegate handler);
        void Clear();
    }
}
