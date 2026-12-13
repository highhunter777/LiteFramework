using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Scope
{
    /// <summary>逆序关闭托管资源，并在强制关闭时同步释放。</summary>
    public sealed class AsyncShutdownStack
    {
        private readonly object _gate = new();
        private readonly Stack<(Func<CancellationToken, ValueTask> Shutdown, Action Dispose)> _entries = new();
        private bool _closing;
        private bool _forced;
        private Action _pendingFallback;

        public bool IsClosing { get { lock (_gate) return _closing; } }

        public void Own(IDisposable resource)
        {
            if (resource == null) throw new ArgumentNullException(nameof(resource));
            Own(resource.Dispose);
        }

        public void Own(Action dispose) => Add(null, dispose ?? throw new ArgumentNullException(nameof(dispose)));

        public void OwnAsync(Func<CancellationToken, ValueTask> shutdown, Action forceDispose = null) =>
            Add(shutdown ?? throw new ArgumentNullException(nameof(shutdown)), forceDispose);

        public async ValueTask ShutdownAsync(CancellationToken ct = default)
        {
            lock (_gate)
            {
                if (_closing) return;
                _closing = true;
            }

            try
            {
                while (true)
                {
                    ValueTask shutdown;
                    lock (_gate)
                    {
                        if (_forced || _entries.Count == 0) return;
                        ct.ThrowIfCancellationRequested();
                        var entry = _entries.Pop();
                        if (entry.Shutdown == null)
                        {
                            InvokeSafely(entry.Dispose);
                            continue;
                        }

                        _pendingFallback = entry.Dispose;
                        shutdown = StartShutdown(entry.Shutdown, ct);
                    }

                    try { await shutdown; }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        lock (_gate) InvokePendingFallback();
                    }

                    lock (_gate) _pendingFallback = null;
                }
            }
            catch (OperationCanceledException)
            {
                ForceDispose();
                throw;
            }
        }

        public void ForceDispose()
        {
            lock (_gate)
            {
                if (_forced) return;
                _closing = true;
                _forced = true;
                InvokePendingFallback();
                while (_entries.Count > 0) InvokeSafely(_entries.Pop().Dispose);
            }
        }

        private void Add(Func<CancellationToken, ValueTask> shutdown, Action dispose)
        {
            lock (_gate)
            {
                if (_closing) throw new ObjectDisposedException(nameof(AsyncShutdownStack));
                _entries.Push((shutdown, dispose));
            }
        }

        private void InvokePendingFallback()
        {
            Action fallback = _pendingFallback;
            _pendingFallback = null;
            InvokeSafely(fallback);
        }

        private static async ValueTask StartShutdown(Func<CancellationToken, ValueTask> shutdown, CancellationToken ct) =>
            await shutdown(ct);

        private static void InvokeSafely(Action dispose)
        {
            try { dispose?.Invoke(); }
            catch (Exception) { /* 单个资源释放失败时继续关闭剩余资源。 */ }
        }
    }
}
