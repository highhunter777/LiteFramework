using System;
using System.Collections.Concurrent;
using System.Threading;

namespace LiteFramework.Core.Threading
{
    /// <summary>
    /// 将跨线程回调投递到创建线程处理。
    /// </summary>
    public sealed class MainThreadDispatcher : IMainThreadDispatcher, IDisposable
    {
        private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;
        private readonly Action<Exception> _onError;
        private ConcurrentQueue<WorkItem> _queue = new();

        public MainThreadDispatcher(int maxActionsPerTick = 1024, Action<Exception> onError = null)
        {
            if (maxActionsPerTick < 0) throw new ArgumentOutOfRangeException(nameof(maxActionsPerTick));
            MaxActionsPerTick = maxActionsPerTick;
            _onError = onError;
        }

        public bool IsDisposed => Volatile.Read(ref _queue) == null;
        public int MaxActionsPerTick { get; }
        public bool IsMainThread => Thread.CurrentThread.ManagedThreadId == _threadId;

        public void Post(Action action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            GetQueue().Enqueue(new WorkItem(action));
        }

        public void Post<TState>(Action<TState> action, TState state)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            GetQueue().Enqueue(new WorkItem(new StatefulWorkItem<TState>(action, state)));
        }

        public void Tick(float deltaTime)
        {
            var queue = GetQueue();
            if (!IsMainThread) throw new InvalidOperationException("Only the main thread can drain the dispatcher.");
            int processed = 0;
            while (Volatile.Read(ref _queue) != null && (MaxActionsPerTick == 0 || processed < MaxActionsPerTick)
                && queue.TryDequeue(out var action))
            {
                processed++;
                try { action.Invoke(); }
                catch (Exception error)
                {
                    try { _onError?.Invoke(error); }
                    catch (Exception) { /* 错误处理回调失败时继续处理队列。 */ }
                }
            }
        }

        public void Dispose() => Interlocked.Exchange(ref _queue, null);

        private ConcurrentQueue<WorkItem> GetQueue() =>
            Volatile.Read(ref _queue) ?? throw new ObjectDisposedException(nameof(MainThreadDispatcher));

        /// <summary>
        /// 封装待在主线程执行的回调。
        /// </summary>
        private readonly struct WorkItem
        {
            private readonly Action _action;
            private readonly IStatefulWorkItem _stateful;

            public WorkItem(Action action) { _action = action; _stateful = null; }
            public WorkItem(IStatefulWorkItem stateful) { _stateful = stateful; _action = null; }

            public void Invoke()
            {
                if (_action != null) _action();
                else _stateful.Invoke();
            }
        }

        /// <summary>
        /// 为携带状态的排队回调提供统一的执行入口。
        /// </summary>
        private interface IStatefulWorkItem
        {
            void Invoke();
        }

        /// <summary>
        /// 保存强类型状态并在主线程调用对应回调。
        /// </summary>
        private sealed class StatefulWorkItem<TState> : IStatefulWorkItem
        {
            private readonly Action<TState> _action;
            private readonly TState _state;

            public StatefulWorkItem(Action<TState> action, TState state)
            {
                _action = action;
                _state = state;
            }

            public void Invoke() => _action(_state);
        }
    }
}
