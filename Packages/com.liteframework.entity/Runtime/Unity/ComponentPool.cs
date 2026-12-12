using System;
using LiteFramework.Entity.Core;
using UnityEngine;

namespace LiteFramework.Entity.Unity
{
    /// <summary>在主线程复用同一预制体的强类型组件。</summary>
    public sealed class ComponentPool<T> : IDisposable where T : Component
    {
        private readonly T _prefab;
        private readonly Transform _root;
        private readonly int _maxIdle;
        private PoolStorage<T> _storage;
        private bool _disposed;

        public ComponentPool(T prefab, int maxIdle = EntityDescriptor.DefaultMaxIdle, Transform parent = null)
        {
            if (prefab == null) throw new ArgumentNullException(nameof(prefab));
            if (maxIdle < 0) throw new ArgumentOutOfRangeException(nameof(maxIdle));
            _prefab = prefab;
            _maxIdle = maxIdle;
            _root = PoolStorage<T>.CreateRoot(nameof(ComponentPool<T>), parent);
            _storage = CreateStorage();
        }

        public void Prewarm(int count)
        {
            ThrowIfDisposed();
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            _storage.Prewarm(count, _maxIdle);
        }

        public T Spawn(Transform parent = null) => Spawn(Vector3.zero, Quaternion.identity, parent);

        public T Spawn(Vector3 position, Quaternion rotation, Transform parent = null)
        {
            ThrowIfDisposed();
            return _storage.Spawn(parent, position, rotation);
        }

        public bool Release(T instance)
        {
            ThrowIfDisposed();
            return _storage.Release(instance, _maxIdle);
        }

        public void Clear()
        {
            ThrowIfDisposed();
            PoolStorage<T> storage = _storage;
            _storage = CreateStorage();
            storage.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { _storage.Clear(); }
            finally { if (_root != null) PoolStorage<T>.Destroy(_root.gameObject); }
        }

        private PoolStorage<T> CreateStorage() => new PoolStorage<T>(_prefab, _root, instance => instance.gameObject);

        private void ThrowIfDisposed()
        {
            if (_disposed || _root == null) throw new ObjectDisposedException(nameof(ComponentPool<T>));
        }
    }
}
