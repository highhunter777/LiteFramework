// Responsibility: Shares loads by key and unloads each asset after its last lease is released.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Contracts.Asset;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Logging;

namespace LiteFramework.Runtime.Asset
{
    public sealed class SharedLoadCoordinator<TKey, TAsset> : IDisposable where TAsset : class
    {
        private readonly object _gate = new object();
        private readonly Dictionary<TKey, Entry> _entries = new Dictionary<TKey, Entry>();
        private readonly Func<TKey, CancellationToken, Task<TAsset>> _load;
        private readonly Action<TKey, TAsset> _unload;
        private bool _disposed;

        public SharedLoadCoordinator(Func<TKey, CancellationToken, Task<TAsset>> load, Action<TKey, TAsset> unload)
        {
            _load = load ?? throw new ArgumentNullException(nameof(load));
            _unload = unload ?? throw new ArgumentNullException(nameof(unload));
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
                asset = await _load(entry.Key, entry.Closed.Token).ConfigureAwait(false);
                if (asset == null) throw new LiteException(AssetErrorCodes.NotFound, $"Asset '{entry.Key}' was not found.");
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
                    entry.Asset = asset;
                    entry.Result.TrySetResult(asset);
                    asset = null;
                }
            }

            entry.LoadFinished();
            if (asset != null)
            {
                try { _unload(entry.Key, asset); }
                catch (Exception ex) { Log.For(nameof(SharedLoadCoordinator<TKey, TAsset>)).Error("Unloading an abandoned asset failed.", ex); }
            }
        }

        private async Task<AssetLease<TAsset>> WaitAsync(Entry entry, CancellationToken ct)
        {
            try
            {
                if (ct.CanBeCanceled && !entry.Result.Task.IsCompleted)
                {
                    var cancellation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using (ct.Register(() => cancellation.TrySetResult(true)))
                        await Task.WhenAny(entry.Result.Task, cancellation.Task).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                }

                TAsset asset = await entry.Result.Task.ConfigureAwait(false);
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
                if (entry.Retired || --entry.Claims != 0) return;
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
            if (entry.Asset != null) _unload(entry.Key, entry.Asset);
            entry.CancelLoad();
        }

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
