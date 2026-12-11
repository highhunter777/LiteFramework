// Responsibility: Dispatches queued callbacks through an explicitly driven thread dispatcher.
using System;
using System.Collections;
using System.Collections.Generic;
using LiteFramework.Core.Clock;
using System.Collections.Concurrent;
using LiteFramework.Core.Diagnostics;
using LiteFramework.Core.Logging;

namespace LiteFramework.Core.Threading
{
    public interface IMainThreadDispatcher : ITickable
    {
        void Post(Action action);   // 任意线程可调；主线程帧首执行
    }

    public sealed class MainThreadDispatcher : IMainThreadDispatcher, IModuleStats, IDisposable
    {
        private readonly ConcurrentQueue<Action> _queue = new();
        private readonly int _maxActionsPerTick;   // 0 = 不限；默认上限防止后台洪泛拖住一帧
        private readonly object _lifecycleGate = new object();
        private bool _disposed;

        public MainThreadDispatcher(int maxActionsPerTick = 1024)
        {
            if (maxActionsPerTick < 0) throw new ArgumentOutOfRangeException(nameof(maxActionsPerTick));
            _maxActionsPerTick = maxActionsPerTick;
        }

        public int MaxActionsPerTick => _maxActionsPerTick;

        public void Post(Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            lock (_lifecycleGate)
            {
                ThrowIfDisposed();
                _queue.Enqueue(action);
            }
        }

        // 由 GameEntry 驱动 → Tick 必然主线程,消费与 Log 皆线程安全。
        public void Tick(float realDelta)
        {
            ThrowIfDisposed();
            int processed = 0;
            while ((_maxActionsPerTick == 0 || processed < _maxActionsPerTick)
                   && _queue.TryDequeue(out var action))
            {
                processed++;
                try { action(); }
                catch (Exception ex) { Log.For("MainThreadDispatcher").Error(ex.Message, ex); }  // 单回调失败不炸队列
            }
        }

        public string StatsName => "MainThreadDispatcher";

        public void Snapshot(Dictionary<string, string> into)
        {
            ThrowIfDisposed();
            into.Clear();
            into["队列长度"] = _queue.Count.ToString();
            into["本帧上限"] = _maxActionsPerTick == 0 ? "不限" : _maxActionsPerTick.ToString();
        }

        public void Dispose()
        {
            lock (_lifecycleGate)
            {
                ThrowIfDisposed();
                _disposed = true;
                while (_queue.TryDequeue(out _)) { }
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(MainThreadDispatcher));
        }
    }
}
