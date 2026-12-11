// Responsibility: Releases owned services in reverse order with a synchronous fallback.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Runtime.Boot
{
    public sealed class ShutdownStack
    {
        private readonly object _gate = new object();
        private readonly Stack<Entry> _entries = new Stack<Entry>();
        private Entry _active;
        private bool _closing;
        private bool _closed;

        public void Own(IDisposable resource)
        {
            if (resource == null) throw new ArgumentNullException(nameof(resource));
            Own(resource.Dispose);
        }

        public void Own(Action dispose) => Add(new Entry(null, dispose ?? throw new ArgumentNullException(nameof(dispose))));

        public void OwnAsync(Func<CancellationToken, Task> shutdown, Action forceDispose = null)
            => Add(new Entry(shutdown ?? throw new ArgumentNullException(nameof(shutdown)), forceDispose));

        private void Add(Entry entry)
        {
            lock (_gate)
            {
                ThrowIfClosed();
                if (_closing) throw new InvalidOperationException("Shutdown is already running.");
                _entries.Push(entry);
            }
        }

        public async Task ShutdownAsync(CancellationToken ct = default)
        {
            lock (_gate)
            {
                ThrowIfClosed();
                if (_closing) throw new InvalidOperationException("Shutdown is already running.");
                _closing = true;
            }

            var failures = new List<Exception>();
            while (true)
            {
                Entry entry;
                lock (_gate)
                {
                    if (_closed || _entries.Count == 0)
                    {
                        _closed = true;
                        break;
                    }
                    entry = _active = _entries.Pop();
                }

                try
                {
                    if (entry.Shutdown == null || ct.IsCancellationRequested) entry.Force();
                    else await entry.Shutdown(ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    if (!(ex is OperationCanceledException && ct.IsCancellationRequested)) failures.Add(ex);
                    TryForce(entry, failures);
                }
                finally
                {
                    lock (_gate) _active = null;
                }
            }

            if (failures.Count != 0) throw new AggregateException(failures);
            ct.ThrowIfCancellationRequested();
        }

        public void ForceDispose()
        {
            Entry active;
            Entry[] entries;
            lock (_gate)
            {
                ThrowIfClosed();
                _closed = true;
                active = _active;
                entries = _entries.ToArray();
                _entries.Clear();
            }

            var failures = new List<Exception>();
            if (active != null) TryForce(active, failures);
            foreach (Entry entry in entries) TryForce(entry, failures);
            if (failures.Count != 0) throw new AggregateException(failures);
        }

        private void ThrowIfClosed()
        {
            if (_closed) throw new ObjectDisposedException(nameof(ShutdownStack));
        }

        private static void TryForce(Entry entry, List<Exception> failures)
        {
            try { entry.Force(); }
            catch (Exception ex) { failures.Add(ex); }
        }

        private sealed class Entry
        {
            private Action _fallback;
            public Entry(Func<CancellationToken, Task> shutdown, Action fallback)
            {
                Shutdown = shutdown;
                _fallback = fallback;
            }
            public Func<CancellationToken, Task> Shutdown { get; }
            public void Force() => Interlocked.Exchange(ref _fallback, null)?.Invoke();
        }
    }
}
