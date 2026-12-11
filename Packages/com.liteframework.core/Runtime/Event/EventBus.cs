using System;
using System.Collections.Generic;
using System.Threading;

namespace LiteFramework.Core.Event
{
    /// <summary>
    /// 按事件类型分发强类型事件。
    /// </summary>
    public sealed class EventBus : IEventBus
    {
        private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;
        private readonly Dictionary<Type, object> _channels = new();
        private readonly Action<Exception> _onError;
        private bool _disposed;

        public EventBus(Action<Exception> onError = null) => _onError = onError;

        public IDisposable Subscribe<T>(EventHandler<T> handler)
        {
            EnsureOpen();
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (!_channels.TryGetValue(typeof(T), out var channel))
            {
                channel = new Channel<T>(this);
                _channels.Add(typeof(T), channel);
            }

            var typed = (Channel<T>)channel;
            var subscription = new Subscription<T>(typed, handler);
            typed.Listeners.Add(subscription);
            return subscription;
        }

        public void Publish<T>(in T message)
        {
            EnsureOpen();
            if (_channels.TryGetValue(typeof(T), out var channel))
                ((Channel<T>)channel).Publish(in message);
        }

        public void Dispose()
        {
            EnsureThread();
            _disposed = true;
            _channels.Clear();
        }

        private void EnsureOpen()
        {
            EnsureThread();
            if (_disposed) throw new ObjectDisposedException(nameof(EventBus));
        }

        private void EnsureThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != _threadId)
                throw new InvalidOperationException("EventBus must be used on its creating thread.");
        }

        /// <summary>
        /// 管理一种事件的监听器及派发期间的订阅变更。
        /// </summary>
        private sealed class Channel<T>
        {
            public readonly EventBus Owner;
            public readonly List<Subscription<T>> Listeners = new();
            private int _publishing;
            private bool _needsCompaction;

            public Channel(EventBus owner) => Owner = owner;

            public void Publish(in T message)
            {
                int count = Listeners.Count;
                _publishing++;
                try
                {
                    for (int i = 0; i < count && !Owner._disposed; i++)
                    {
                        try { Listeners[i].Handler?.Invoke(in message); }
                        catch (Exception error)
                        {
                            try { Owner._onError?.Invoke(error); }
                            catch (Exception) { /* 错误处理回调失败时继续派发其他订阅。 */ }
                        }
                    }
                }
                finally
                {
                    if (--_publishing == 0 && _needsCompaction)
                    {
                        Listeners.RemoveAll(item => item.Handler == null);
                        _needsCompaction = false;
                        RemoveIfEmpty();
                    }
                }
            }

            public void Remove(Subscription<T> subscription)
            {
                if (_publishing != 0)
                {
                    _needsCompaction = true;
                    return;
                }

                Listeners.Remove(subscription);
                RemoveIfEmpty();
            }

            private void RemoveIfEmpty()
            {
                if (Listeners.Count == 0) Owner._channels.Remove(typeof(T));
            }
        }

        /// <summary>
        /// 持有事件订阅，释放时取消订阅。
        /// </summary>
        private sealed class Subscription<T> : IDisposable
        {
            private Channel<T> _channel;
            public EventHandler<T> Handler { get; private set; }

            public Subscription(Channel<T> channel, EventHandler<T> handler)
            {
                _channel = channel;
                Handler = handler;
            }

            public void Dispose()
            {
                var channel = _channel;
                if (channel == null) return;
                channel.Owner.EnsureThread();
                _channel = null;
                Handler = null;
                channel.Remove(this);
            }
        }
    }
}
