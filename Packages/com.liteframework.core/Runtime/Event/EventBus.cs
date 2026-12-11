// Responsibility: Provides EventBus primitives for the LiteFramework core.
using System;
using System.Collections.Generic;
using System.Threading;

namespace LiteFramework.Core.Event
{
    /// <summary>轻量主线程同步事件总线：零队列、零闭包订阅、无 Tick 依赖。</summary>
    public sealed class EventBus : IEventBus
    {
        private readonly Dictionary<Type, IEventChannel> _channels = new Dictionary<Type, IEventChannel>(32);
        private readonly Dictionary<Type, IEventChannel> _signals = new Dictionary<Type, IEventChannel>(8);
        private readonly int _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        private bool _disposed;

        public bool IsDisposed => _disposed;

        public IEventSubscription Subscribe<T>(Action<T> handler) where T : class
        {
            EnsureMainThread();
            ThrowIfDisposed();
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            EventChannel<T> channel = GetOrAddChannel<T>();
            channel.Add(handler);
            return new EventSubscription(this, channel, handler);
        }

        public void Publish<T>(T evt) where T : class
        {
            EnsureMainThread();
            ThrowIfDisposed();
            if (evt == null) throw new ArgumentNullException(nameof(evt));
            if (_channels.TryGetValue(typeof(T), out IEventChannel ch))
                ((EventChannel<T>)ch).Publish(evt);
        }

        public IEventSubscription SubscribeSignal<T>(SignalHandler<T> handler) where T : struct
        {
            EnsureMainThread();
            ThrowIfDisposed();
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            SignalChannel<T> channel = GetOrAddSignalChannel<T>();
            channel.Add(handler);
            return new EventSubscription(this, channel, handler);
        }

        public void PublishSignal<T>(in T signal) where T : struct
        {
            EnsureMainThread();
            ThrowIfDisposed();
            if (_signals.TryGetValue(typeof(T), out IEventChannel ch))
                ((SignalChannel<T>)ch).Publish(in signal);
        }

        /// <summary>查询指定引用型事件的当前订阅者数（诊断/测试用）。</summary>
        public int SubscriberCount<T>() where T : class
        {
            EnsureMainThread();
            ThrowIfDisposed();
            return _channels.TryGetValue(typeof(T), out IEventChannel ch) ? ch.SubscriberCount : 0;
        }

        public void Dispose()
        {
            EnsureMainThread();
            if (_disposed) return;
            _disposed = true;

            foreach (IEventChannel channel in _channels.Values) channel.Clear();
            _channels.Clear();
            foreach (IEventChannel channel in _signals.Values) channel.Clear();
            _signals.Clear();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(EventBus));
        }

        private void EnsureMainThread()
        {
            int current = Thread.CurrentThread.ManagedThreadId;
            if (current != _mainThreadId)
                throw new InvalidOperationException($"EventBus 只能主线程访问（构造线程 {_mainThreadId}，当前 {current}）");
        }

        private EventChannel<T> GetOrAddChannel<T>() where T : class
        {
            if (_channels.TryGetValue(typeof(T), out IEventChannel ch)) return (EventChannel<T>)ch;
            var created = new EventChannel<T>();
            _channels[typeof(T)] = created;
            return created;
        }

        private SignalChannel<T> GetOrAddSignalChannel<T>() where T : struct
        {
            if (_signals.TryGetValue(typeof(T), out IEventChannel ch)) return (SignalChannel<T>)ch;
            var created = new SignalChannel<T>();
            _signals[typeof(T)] = created;
            return created;
        }
    }

    internal sealed class EventSubscription : IEventSubscription
    {
        private EventBus _owner;
        private IEventChannel _channel;
        private Delegate _handler;
        private int _disposed;

        public EventSubscription(EventBus owner, IEventChannel channel, Delegate handler)
        {
            _owner = owner;
            _channel = channel;
            _handler = handler;
        }

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0 || (_owner != null && _owner.IsDisposed);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            IEventChannel channel = _channel;
            Delegate handler = _handler;
            _channel = null;
            _handler = null;
            _owner = null;
            channel?.Remove(handler);
        }
    }
}
