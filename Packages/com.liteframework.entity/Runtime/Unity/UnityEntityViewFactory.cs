using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Entity.Core;
using LiteFramework.Entity.Core.Contracts;
using UnityEngine;

namespace LiteFramework.Entity.Unity
{
    /// <summary>通过预制体资源池借还实现实体视图契约的组件。</summary>
    public sealed class UnityEntityViewFactory : IEntityViewFactory, IDisposable
    {
        private readonly AssetPrefabPool _pool;
        private readonly Transform _spawnParent;
        private readonly Dictionary<IEntityView, GameObject> _borrowed = new();
        private bool _disposed;

        public UnityEntityViewFactory(IAssetService assets, Transform spawnParent = null, Transform poolParent = null)
        {
            _pool = new AssetPrefabPool(assets, poolParent);
            _spawnParent = spawnParent;
        }

        public async ValueTask<IEntityView> AcquireAsync(EntityDescriptor descriptor, CancellationToken ct)
        {
            ThrowIfDisposed();
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            GameObject instance = await _pool.SpawnAsync(descriptor.EntityKey, descriptor.Group, _spawnParent,
                Vector3.zero, Quaternion.identity, ct);
            if (instance == null) return null;
            try
            {
                ThrowIfDisposed();
                ct.ThrowIfCancellationRequested();
                if (instance.TryGetComponent(out IEntityView view))
                {
                    _borrowed.Add(view, instance);
                    return view;
                }
                Debug.LogWarning($"预制体根对象缺少实体视图组件：{descriptor.EntityKey}。");
            }
            catch
            {
                if (!_disposed) _pool.Release(descriptor.EntityKey, descriptor.Group, instance, 0);
                throw;
            }
            _pool.Release(descriptor.EntityKey, descriptor.Group, instance, 0);
            return null;
        }

        public void Release(EntityDescriptor descriptor, IEntityView view)
        {
            ThrowIfDisposed();
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            if (view == null) throw new ArgumentNullException(nameof(view));
            if (!_borrowed.TryGetValue(view, out GameObject instance))
                throw new InvalidOperationException("实体视图不属于此工厂的借用记录。");
            _borrowed.Remove(view);
            _pool.Release(descriptor.EntityKey, descriptor.Group, instance, descriptor.MaxIdle);
        }

        public void ClearPool(string group = null)
        {
            ThrowIfDisposed();
            _pool.ClearIdle(group);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _borrowed.Clear();
            _pool.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UnityEntityViewFactory));
        }
    }
}
