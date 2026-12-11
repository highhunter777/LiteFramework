using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;

namespace LiteFramework.Core.Asset
{
    /// <summary>
    /// 合并同键资源的并发加载，并在最后一个租约归还后卸载资源。
    /// </summary>
    public sealed class SharedLoadCoordinator<TKey, TAsset> : IDisposable where TAsset : class
    {
        private readonly object _gate = new object();
        private readonly Dictionary<TKey, Entry> _entries = new Dictionary<TKey, Entry>();
        private readonly Func<TKey, CancellationToken, Task<TAsset>> _load;
        private readonly Action<TKey, TAsset> _unload;
        private readonly Action<Exception> _onCleanupError;
        private bool _disposed;

        public SharedLoadCoordinator(Func<TKey, CancellationToken, Task<TAsset>> load, Action<TKey, TAsset> unload,
            Action<Exception> onCleanupError = null)
        {
            _load = load ?? throw new ArgumentNullException(nameof(load));
            _unload = unload ?? throw new ArgumentNullException(nameof(unload));
            _onCleanupError = onCleanupError;
        }

        public ValueTask<AssetLease<TAsset>> AcquireAsync(TKey key, CancellationToken ct = default)
        {
            Entry entry;
            bool start;
            lock (_gate)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(SharedLoadCoordinator<TKey, TAsset>));
                ct.ThrowIfCancellationRequested();
                start = !_entries.TryGetValue(key, out entry);
                if (start) _entries.Add(key, entry = new Entry(key));
                entry.Claims++;
                if (entry.Asset != null) return new ValueTask<AssetLease<TAsset>>(CreateLease(entry, entry.Asset));
            }

            if (start) _ = LoadAsync(entry);
            return new ValueTask<AssetLease<TAsset>>(WaitAsync(entry, ct));
        }

        private async Task LoadAsync(Entry entry)
        {
            TAsset asset;
            try
            {
                asset = await _load(entry.Key, entry.Closed.Token);
                if (asset == null) throw new LiteException(AssetErrorCodes.NotFound, $"Asset '{entry.Key}' was not found.", kind: ErrorKind.NotFound);
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    if (!entry.Retired) Retire(entry);
                    if (ex is OperationCanceledException) entry.Result.TrySetCanceled();
                    else if (entry.Result.TrySetException(ex)) _ = entry.Result.Task.Exception;
                }
                entry.LoadFinished();
                return;
            }

            lock (_gate)
            {
                if (!entry.Retired)
                {
                    if (entry.Claims == 0)
                    {
                        Retire(entry);
                        entry.Result.TrySetCanceled();
                    }
                    else
                    {
                        entry.Asset = asset;
                        entry.Result.TrySetResult(asset);
                        asset = null;
                    }
                }
            }

            entry.LoadFinished();
            if (asset != null) Unload(entry.Key, asset);
        }

        private async Task<AssetLease<TAsset>> WaitAsync(Entry entry, CancellationToken ct)
        {
            try
            {
                if (ct.CanBeCanceled && !entry.Result.Task.IsCompleted)
                {
                    var cancellation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using (ct.Register(() => cancellation.TrySetResult(true)))
                        await Task.WhenAny(entry.Result.Task, cancellation.Task);
                    ct.ThrowIfCancellationRequested();
                }

                TAsset asset = await entry.Result.Task;
                lock (_gate)
                {
                    if (entry.Retired) throw new ObjectDisposedException(nameof(SharedLoadCoordinator<TKey, TAsset>));
                    return CreateLease(entry, asset);
                }
            }
            catch
            {
                Release(entry);
                throw;
            }
        }

        private AssetLease<TAsset> CreateLease(Entry entry, TAsset asset) => new AssetLease<TAsset>(asset, () => Release(entry));

        private void Release(Entry entry)
        {
            lock (_gate)
            {
                // 先前等待者取消后，尚未完成的加载仍可服务新的调用方。
                if (entry.Retired || --entry.Claims != 0 || entry.Asset == null) return;
                Retire(entry);
            }
            Cleanup(entry);
        }

        private void Retire(Entry entry)
        {
            _entries.Remove(entry.Key);
            entry.Retired = true;
        }

        public void Dispose()
        {
            Entry[] entries;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                entries = new Entry[_entries.Count];
                _entries.Values.CopyTo(entries, 0);
                foreach (Entry entry in entries)
                {
                    entry.Retired = true;
                    if (entry.Result.TrySetException(new ObjectDisposedException(nameof(SharedLoadCoordinator<TKey, TAsset>))))
                        _ = entry.Result.Task.Exception;
                }
                _entries.Clear();
            }

            List<Exception> failures = null;
            foreach (Entry entry in entries)
            {
                try { Cleanup(entry); }
                catch (Exception ex) { (failures ??= new List<Exception>()).Add(ex); }
            }
            if (failures != null) throw new AggregateException(failures);
        }

        private void Cleanup(Entry entry)
        {
            try { if (entry.Asset != null) Unload(entry.Key, entry.Asset); }
            finally { entry.CancelLoad(); }
        }

        private void Unload(TKey key, TAsset asset)
        {
            try { _unload(key, asset); }
            catch (Exception error)
            {
                try { _onCleanupError?.Invoke(error); }
                catch (Exception) { /* 清理错误回调失败时保留原有释放流程。 */ }
            }
        }

        /// <summary>
        /// 跟踪单个资源的加载任务、取消状态与引用计数。
        /// </summary>
        private sealed class Entry
        {
            private readonly object _cancellationGate = new object();
            private bool _loading = true;
            public Entry(TKey key) { Key = key; }
            public readonly TKey Key;
            public readonly TaskCompletionSource<TAsset> Result = new TaskCompletionSource<TAsset>(TaskCreationOptions.RunContinuationsAsynchronously);
            public readonly CancellationTokenSource Closed = new CancellationTokenSource();
            public int Claims;
            public bool Retired;
            public TAsset Asset;

            public void CancelLoad()
            {
                lock (_cancellationGate)
                {
                    if (_loading) Closed.Cancel();
                }
            }

            public void LoadFinished()
            {
                lock (_cancellationGate)
                {
                    _loading = false;
                    Closed.Dispose();
                }
            }
        }
    }
}
