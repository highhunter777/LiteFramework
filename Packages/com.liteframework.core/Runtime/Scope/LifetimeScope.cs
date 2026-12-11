using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Scope
{
    /// <summary>
    /// 管理取消边界及作用域资源的释放。
    /// </summary>
    public sealed class LifetimeScope : IDisposable, IAsyncDisposable
    {
        private readonly object _gate = new();
        private readonly CancellationTokenSource _source;
        private readonly HashSet<object> _registered = new(ReferenceEqualityComparer.Instance);
        private readonly List<Resource> _owned = new();
        private readonly List<Exception> _failures = new();
        private Task _disposal;
        private bool _requiresAsync;
        private int _cancelCalls;
        private bool _resourcesReleased;

        public LifetimeScope(string name, LifetimeScope parent = null, CancellationToken externalCancellationToken = default)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Parent = parent;
            parent?.EnsureOpen();
            _source = parent != null && externalCancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(parent.Token, externalCancellationToken)
                : parent != null
                    ? CancellationTokenSource.CreateLinkedTokenSource(parent.Token)
                    : externalCancellationToken.CanBeCanceled
                        ? CancellationTokenSource.CreateLinkedTokenSource(externalCancellationToken)
                        : new CancellationTokenSource();
            Token = _source.Token;
        }

        public string Name { get; }
        public LifetimeScope Parent { get; }
        public CancellationToken Token { get; }
        public int OwnedCount { get { lock (_gate) return _disposal == null ? _owned.Count : 0; } }
        public bool IsDisposed { get { lock (_gate) return _disposal != null; } }
        public IReadOnlyList<Exception> DisposeFailures { get { lock (_gate) return _failures.ToArray(); } }

        public LifetimeScope CreateChild(string name, CancellationToken externalCancellationToken = default) =>
            new LifetimeScope(name, this, externalCancellationToken);

        public T Register<T>(T resource) where T : IDisposable
        {
            if (resource == null) throw new ArgumentNullException(nameof(resource));
            Add(resource, new Resource(resource.Dispose));
            return resource;
        }

        public void Own(Action dispose) =>
            Add(null, new Resource(dispose ?? throw new ArgumentNullException(nameof(dispose))));

        public void OwnAsync(IAsyncDisposable resource)
        {
            if (resource == null) throw new ArgumentNullException(nameof(resource));
            Add(resource, new Resource(resource.DisposeAsync));
        }

        public void OwnAsync(Func<ValueTask> dispose) =>
            Add(null, new Resource(dispose ?? throw new ArgumentNullException(nameof(dispose))));

        public void Cancel()
        {
            lock (_gate)
            {
                ThrowIfClosed();
                _cancelCalls++;
            }

            try { _source.Cancel(); }
            finally { FinishCancellation(); }
        }

        public void Dispose() => BeginDispose(asynchronous: false);
        public ValueTask DisposeAsync() => new ValueTask(BeginDispose(asynchronous: true));

        private void Add(object identity, Resource resource)
        {
            lock (_gate)
            {
                ThrowIfClosed();
                if (identity != null && !_registered.Add(identity)) return;
                _owned.Add(resource);
                _requiresAsync |= resource.Async != null;
            }
        }

        private Task BeginDispose(bool asynchronous)
        {
            TaskCompletionSource<bool> completion;
            lock (_gate)
            {
                if (_disposal != null) return _disposal;
                if (!asynchronous && _requiresAsync)
                    throw new InvalidOperationException("Use DisposeAsync to release asynchronous resources.");
                completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _disposal = completion.Task;
                _registered.Clear();
                _cancelCalls++;
            }

            _ = DisposeResourcesAsync(completion);
            return completion.Task;
        }

        private async Task DisposeResourcesAsync(TaskCompletionSource<bool> completion)
        {
            try { _source.Cancel(); }
            catch (Exception error) { Record(error); }
            finally { FinishCancellation(); }

            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                var resource = _owned[i];
                try
                {
                    if (resource.Async != null) await resource.Async();
                    else resource.Sync();
                }
                catch (Exception error) { Record(error); }
            }

            lock (_gate)
            {
                _owned.Clear();
                _resourcesReleased = true;
                if (_cancelCalls == 0) _source.Dispose();
            }
            completion.SetResult(true);
        }

        private void FinishCancellation()
        {
            lock (_gate)
            {
                if (--_cancelCalls == 0 && _resourcesReleased) _source.Dispose();
            }
        }

        private void Record(Exception error)
        {
            lock (_gate) _failures.Add(error);
        }

        private void EnsureOpen()
        {
            lock (_gate) ThrowIfClosed();
        }

        private void ThrowIfClosed()
        {
            if (_disposal != null) throw new ObjectDisposedException(nameof(LifetimeScope));
        }

        /// <summary>
        /// 记录作用域托管的资源及其释放操作。
        /// </summary>
        private readonly struct Resource
        {
            public readonly Action Sync;
            public readonly Func<ValueTask> Async;

            public Resource(Action sync) { Sync = sync; Async = null; }
            public Resource(Func<ValueTask> async) { Sync = null; Async = async; }
        }

        /// <summary>
        /// 按对象引用判断托管资源是否已登记。
        /// </summary>
        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            public static readonly ReferenceEqualityComparer Instance = new();

            public new bool Equals(object x, object y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
