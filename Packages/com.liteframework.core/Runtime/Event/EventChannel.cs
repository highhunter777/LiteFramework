// Responsibility: Provides EventChannel primitives for the LiteFramework core.
using System;
using System.Collections.Generic;
using LiteFramework.Core.Logging;

namespace LiteFramework.Core.Event
{
    /// <summary>引用型事件通道：按注册序同步派发、外层复用快照、支持嵌套重入防环。</summary>
    internal sealed class EventChannel<T> : IEventChannel where T : class
    {
        private const int MaxDepth = 16;
        private readonly List<Action<T>> _subs = new List<Action<T>>(4);
        private Action<T>[] _snapshot = Array.Empty<Action<T>>();
        private int _depth;

        public int SubscriberCount => _subs.Count;

        public void Add(Action<T> handler) => _subs.Add(handler);

        public void Remove(Delegate handler)
        {
            if (handler is Action<T> typed) _subs.Remove(typed);
        }

        public void Clear()
        {
            _subs.Clear();
            _snapshot = Array.Empty<Action<T>>();
            _depth = 0;
        }

        public void Publish(T e)
        {
            int n = _subs.Count;
            if (n == 0) return;
            if (_depth >= MaxDepth)
            {
                Log.For("Event").Error($"EventBus 重入深度达到上限（{MaxDepth}），疑似事件环: {typeof(T).Name}");
                return;
            }

            Action<T>[] buf = _depth == 0 ? Buffer(n) : new Action<T>[n];
            for (int i = 0; i < n; i++) buf[i] = _subs[i];

            _depth++;
            try
            {
                for (int i = 0; i < n; i++)
                {
                    try { buf[i](e); }
                    catch (Exception ex) { Log.For("Event").Error(typeof(T).Name, ex); }
                }
            }
            finally { _depth--; }
        }

        private Action<T>[] Buffer(int n)
        {
            if (_snapshot.Length < n) _snapshot = new Action<T>[n];
            return _snapshot;
        }
    }

    /// <summary>值型信号通道：按注册序零拷贝同步派发，订阅者异常上抛。</summary>
    internal sealed class SignalChannel<T> : IEventChannel where T : struct
    {
        private readonly List<SignalHandler<T>> _subs = new List<SignalHandler<T>>(4);
        private SignalHandler<T>[] _snapshot = Array.Empty<SignalHandler<T>>();
        private int _depth;

        public int SubscriberCount => _subs.Count;

        public void Add(SignalHandler<T> handler) => _subs.Add(handler);

        public void Remove(Delegate handler)
        {
            if (handler is SignalHandler<T> typed) _subs.Remove(typed);
        }

        public void Clear()
        {
            _subs.Clear();
            _snapshot = Array.Empty<SignalHandler<T>>();
            _depth = 0;
        }

        public void Publish(in T signal)
        {
            int n = _subs.Count;
            if (n == 0) return;

            SignalHandler<T>[] buf = _depth == 0 ? Buffer(n) : new SignalHandler<T>[n];
            for (int i = 0; i < n; i++) buf[i] = _subs[i];

            _depth++;
            try
            {
                for (int i = 0; i < n; i++) buf[i](in signal);
            }
            finally { _depth--; }
        }

        private SignalHandler<T>[] Buffer(int n)
        {
            if (_snapshot.Length < n) _snapshot = new SignalHandler<T>[n];
            return _snapshot;
        }
    }
}
