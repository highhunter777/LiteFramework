using System;
using System.Collections.Generic;
using LiteFramework.Entity.Core;
using UnityEngine;

namespace LiteFramework.Entity.Unity
{
    /// <summary>按预制体分别缓存游戏对象，在主线程借出和归还实例。</summary>
    public sealed class GameObjectPool : IDisposable
    {
        private readonly Transform _root;
        private readonly Dictionary<int, PoolStorage<GameObject>> _buckets = new();
        private readonly Dictionary<GameObject, PoolStorage<GameObject>> _owners = new();
        private bool _disposed;

        public GameObjectPool(Transform parent = null)
        {
            _root = PoolStorage<GameObject>.CreateRoot(nameof(GameObjectPool), parent);
        }

        internal bool HasActive
        {
            get
            {
                foreach (PoolStorage<GameObject> bucket in _buckets.Values)
                    if (bucket.HasActive) return true;
                return false;
            }
        }

        public void Prewarm(GameObject prefab, int count, int maxIdle = EntityDescriptor.DefaultMaxIdle)
        {
            ThrowIfDisposed();
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            if (maxIdle < 0) throw new ArgumentOutOfRangeException(nameof(maxIdle));
            GetBucket(prefab).Prewarm(count, maxIdle);
        }

        public GameObject Spawn(GameObject prefab, Transform parent = null) =>
            Spawn(prefab, Vector3.zero, Quaternion.identity, parent);

        public GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)
        {
            ThrowIfDisposed();
            PoolStorage<GameObject> bucket = GetBucket(prefab);
            GameObject instance = bucket.Spawn(parent, position, rotation);
            _owners.Add(instance, bucket);
            return instance;
        }

        public bool Release(GameObject instance, int maxIdle = EntityDescriptor.DefaultMaxIdle)
        {
            ThrowIfDisposed();
            if (maxIdle < 0) throw new ArgumentOutOfRangeException(nameof(maxIdle));
            if (ReferenceEquals(instance, null) || !_owners.TryGetValue(instance, out PoolStorage<GameObject> bucket))
                return false;

            _owners.Remove(instance);
            return bucket.Release(instance, maxIdle);
        }

        internal void ClearIdle()
        {
            ThrowIfDisposed();
            foreach (PoolStorage<GameObject> bucket in _buckets.Values) bucket.ClearIdle();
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
            finally
            {
                if (_root != null) PoolStorage<GameObject>.Destroy(_root.gameObject);
            }
        }

        private void ClearCore()
        {
            if (_buckets.Count == 0) return;
            var buckets = new List<PoolStorage<GameObject>>(_buckets.Values);
            _owners.Clear();
            _buckets.Clear();
            foreach (PoolStorage<GameObject> bucket in buckets) bucket.Clear();
        }

        private PoolStorage<GameObject> GetBucket(GameObject prefab)
        {
            if (prefab == null) throw new ArgumentNullException(nameof(prefab));
            int id = prefab.GetInstanceID();
            if (!_buckets.TryGetValue(id, out PoolStorage<GameObject> bucket))
            {
                bucket = new PoolStorage<GameObject>(prefab, _root, instance => instance);
                _buckets.Add(id, bucket);
            }
            return bucket;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed || _root == null) throw new ObjectDisposedException(nameof(GameObjectPool));
        }
    }
}
