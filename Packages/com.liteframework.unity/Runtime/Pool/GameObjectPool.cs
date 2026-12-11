using System;
using System.Collections.Generic;
using LiteFramework.Core.Asset;
using UnityEngine;

namespace LiteFramework.Unity.Pool
{
    /// <summary>
    /// 持有预制体租约，复用并销毁该预制体的实例。
    /// </summary>
    public sealed class GameObjectPool : IDisposable
    {
        private readonly AssetLease<GameObject> _prefab;
        private readonly Transform _parent;
        private readonly int _maxSize;
        private readonly Action<GameObject> _onRent;
        private readonly Action<GameObject> _onReturn;
        private readonly Stack<GameObject> _available = new();
        private readonly HashSet<GameObject> _leased = new();
        private readonly GameObject _staging;
        private bool _disposed;

        public GameObjectPool(AssetLease<GameObject> prefab, Transform parent = null, int maxSize = 64,
            Action<GameObject> onRent = null, Action<GameObject> onReturn = null)
        {
            _prefab = prefab ?? throw new ArgumentNullException(nameof(prefab));
            if (prefab.Asset == null) throw new ArgumentException("The prefab has been destroyed.", nameof(prefab));
            if (maxSize <= 0) throw new ArgumentOutOfRangeException(nameof(maxSize));
            _parent = parent;
            _maxSize = maxSize;
            _onRent = onRent;
            _onReturn = onReturn;
            _staging = new GameObject($"{prefab.Asset.name} Pool") { hideFlags = HideFlags.HideAndDontSave };
            _staging.SetActive(false);
            if (parent != null) _staging.transform.SetParent(parent, false);
            else if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(_staging);
        }

        public int AvailableCount => _available.Count;
        public int LeasedCount => _leased.Count;

        public void Prewarm(int count)
        {
            ThrowIfDisposed();
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            int target = Math.Min(count, _maxSize);
            while (_available.Count < target) _available.Push(CreateInstance());
        }

        public GameObject Rent()
        {
            ThrowIfDisposed();
            var pose = _prefab.Asset.transform;
            var position = _parent == null ? pose.localPosition : _parent.TransformPoint(pose.localPosition);
            var rotation = _parent == null ? pose.localRotation : _parent.rotation * pose.localRotation;
            return Rent(position, rotation, _parent);
        }

        public GameObject Rent(Vector3 position, Quaternion rotation, Transform parent = null)
        {
            ThrowIfDisposed();
            _leased.RemoveWhere(IsDestroyed);
            GameObject instance = TakeAvailable();
            var target = instance.transform;
            target.SetParent(parent, false);
            target.SetPositionAndRotation(position, rotation);
            _leased.Add(instance);
            try
            {
                _onRent?.Invoke(instance);
                if (instance != null && _leased.Contains(instance)) instance.SetActive(true);
            }
            catch
            {
                _leased.Remove(instance);
                Destroy(instance);
                throw;
            }
            return instance;
        }

        public void Return(GameObject instance)
        {
            ThrowIfDisposed();
            if (ReferenceEquals(instance, null)) throw new ArgumentNullException(nameof(instance));
            if (!_leased.Remove(instance))
            {
                if (instance == null) return;
                throw new InvalidOperationException("The object is not leased from this pool.");
            }
            if (instance == null) return;

            try
            {
                instance.SetActive(false);
                _onReturn?.Invoke(instance);
                if (instance == null) return;
                if (_disposed || _available.Count >= _maxSize) { Destroy(instance); return; }
                instance.transform.SetParent(_staging.transform, false);
                _available.Push(instance);
            }
            catch
            {
                Destroy(instance);
                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var instance in _leased) Destroy(instance);
            foreach (var instance in _available) Destroy(instance);
            _leased.Clear();
            _available.Clear();
            Destroy(_staging);
            _prefab.Dispose();
        }

        private GameObject TakeAvailable()
        {
            while (_available.Count != 0)
            {
                var instance = _available.Pop();
                if (instance != null) return instance;
            }
            return CreateInstance();
        }

        private GameObject CreateInstance()
        {
            var instance = UnityEngine.Object.Instantiate(_prefab.Asset, _staging.transform, false);
            instance.SetActive(false);
            return instance;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameObjectPool));
        }

        private static bool IsDestroyed(GameObject instance) => instance == null;

        private static void Destroy(GameObject instance)
        {
            if (instance == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(instance);
            else UnityEngine.Object.DestroyImmediate(instance);
        }
    }
}
