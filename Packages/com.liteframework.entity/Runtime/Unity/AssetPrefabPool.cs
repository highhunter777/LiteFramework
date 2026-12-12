using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Errors;
using LiteFramework.Entity.Core;
using UnityEngine;

namespace LiteFramework.Entity.Unity
{
    /// <summary>在主线程按地址和分组复用预制体，并持有缓存使用的资源租约。</summary>
    public sealed class AssetPrefabPool : IDisposable
    {
        private sealed class Entry
        {
            public AssetLease<AssetLease<GameObject>> Claim;
            public GameObjectPool Pool;
            public bool RetireWhenIdle;
            public int Pending;
            public GameObject Prefab => Claim.Asset.Asset;
        }

        private readonly SharedLoadCoordinator<string, AssetLease<GameObject>> _loads;
        private readonly Transform _parent;
        private readonly Dictionary<(string Address, string Group), Entry> _entries = new();
        private bool _disposed;

        public AssetPrefabPool(IAssetService assets, Transform parent = null)
        {
            if (assets == null) throw new ArgumentNullException(nameof(assets));
            _parent = parent;
            _loads = new SharedLoadCoordinator<string, AssetLease<GameObject>>(
                (address, ct) => LoadPrefabAsync(assets, address, ct), (_, lease) => lease.Dispose(), Debug.LogException);
        }

        public async ValueTask PrewarmAsync(string assetAddress, int count,
            int maxIdle = EntityDescriptor.DefaultMaxIdle, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            Validate(assetAddress, maxIdle);
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            ct.ThrowIfCancellationRequested();
            if (count == 0 || maxIdle == 0) return;
            Entry entry = await GetEntryAsync((assetAddress, EntityDescriptor.DefaultGroup), ct);
            if (entry != null) entry.Pool.Prewarm(entry.Prefab, count, maxIdle);
        }

        public ValueTask<GameObject> SpawnAsync(string assetAddress, Transform parent = null,
            CancellationToken ct = default) =>
            SpawnAsync(assetAddress, Vector3.zero, Quaternion.identity, parent, ct);

        public ValueTask<GameObject> SpawnAsync(string assetAddress, Vector3 position, Quaternion rotation,
            Transform parent = null, CancellationToken ct = default) =>
            SpawnAsync(assetAddress, EntityDescriptor.DefaultGroup, parent, position, rotation, ct);

        public bool Release(string assetAddress, GameObject instance, int maxIdle = EntityDescriptor.DefaultMaxIdle) =>
            Release(assetAddress, EntityDescriptor.DefaultGroup, instance, maxIdle);

        internal async ValueTask<GameObject> SpawnAsync(string address, string group, Transform parent,
            Vector3 position, Quaternion rotation, CancellationToken ct)
        {
            ThrowIfDisposed();
            Validate(address, 0);
            Entry entry = await GetEntryAsync((address, group), ct);
            return entry?.Pool.Spawn(entry.Prefab, position, rotation, parent);
        }

        internal bool Release(string address, string group, GameObject instance, int maxIdle)
        {
            ThrowIfDisposed();
            Validate(address, maxIdle);
            var key = (address, group);
            if (!_entries.TryGetValue(key, out Entry entry) || entry.Pool == null) return false;
            try { return entry.Pool.Release(instance, entry.RetireWhenIdle ? 0 : maxIdle); }
            finally
            {
                if (entry.RetireWhenIdle && !entry.Pool.HasActive)
                    Remove(key, entry);
            }
        }

        internal void ClearIdle(string group)
        {
            ThrowIfDisposed();
            foreach (var key in new List<(string Address, string Group)>(_entries.Keys))
            {
                if ((group != null && key.Group != group) || !_entries.TryGetValue(key, out Entry entry)) continue;
                if (entry.Pool == null || !entry.Pool.HasActive) Remove(key, entry);
                else
                {
                    entry.RetireWhenIdle = true;
                    entry.Pool.ClearIdle();
                }
            }
        }

        public void Clear()
        {
            ThrowIfDisposed();
            ClearCore();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { ClearCore(); }
            finally { _loads.Dispose(); }
        }

        private async ValueTask<Entry> GetEntryAsync((string Address, string Group) key, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (!_entries.TryGetValue(key, out Entry entry))
            {
                entry = new Entry();
                _entries.Add(key, entry);
            }
            if (entry.Pool != null)
            {
                entry.RetireWhenIdle = false;
                return entry;
            }

            // 不同分组独立缓存实例，并共享同地址的底层资源租约。
            entry.Pending++;
            AssetLease<AssetLease<GameObject>> claim = null;
            try
            {
                claim = await _loads.AcquireAsync(key.Address, ct);
                ThrowIfDisposed();
                ct.ThrowIfCancellationRequested();
                if (!_entries.TryGetValue(key, out Entry current) || current != entry)
                    throw new OperationCanceledException("预制体在加载期间已清池。");
                if (entry.Pool != null)
                {
                    entry.RetireWhenIdle = false;
                    return entry;
                }
                entry.Pool = new GameObjectPool(_parent);
                entry.Claim = claim;
                claim = null;
                return entry;
            }
            catch (LiteException error) when (error.Code == AssetErrorCodes.NotFound)
            {
                Debug.LogWarning($"未找到预制体资源：{key.Address}。");
                return null;
            }
            finally
            {
                entry.Pending--;
                try { claim?.Dispose(); }
                finally
                {
                    if (entry.Pending == 0 && entry.Pool == null) Remove(key, entry);
                }
            }
        }

        private static async Task<AssetLease<GameObject>> LoadPrefabAsync(IAssetService assets, string address,
            CancellationToken ct)
        {
            var loaded = await assets.TryLoadAsync<GameObject>(address, ct);
            AssetLease<GameObject> lease = loaded.Lease;
            if (loaded.Found && lease != null && lease.Asset != null) return lease;
            lease?.Dispose();
            return null;
        }

        private void Remove((string Address, string Group) key, Entry entry)
        {
            if (!_entries.TryGetValue(key, out Entry current) || current != entry) return;
            _entries.Remove(key);
            DisposeEntry(entry);
        }

        private void ClearCore()
        {
            var entries = new List<Entry>(_entries.Values);
            _entries.Clear();
            List<Exception> errors = null;
            foreach (Entry entry in entries)
            {
                try { DisposeEntry(entry); }
                catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            }
            if (errors != null) throw new AggregateException(errors);
        }

        private static void DisposeEntry(Entry entry)
        {
            try { entry.Pool?.Dispose(); }
            finally { entry.Claim?.Dispose(); }
        }

        private static void Validate(string address, int maxIdle)
        {
            if (string.IsNullOrWhiteSpace(address)) throw new ArgumentException("预制体地址不能为空。", nameof(address));
            if (maxIdle < 0) throw new ArgumentOutOfRangeException(nameof(maxIdle));
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AssetPrefabPool));
        }
    }
}
