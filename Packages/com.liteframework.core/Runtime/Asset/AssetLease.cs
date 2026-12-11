using System;
using System.Threading;

namespace LiteFramework.Core.Asset
{
    /// <summary>
    /// 持有已加载资源，并在归还租约时释放一次引用。
    /// </summary>
    public sealed class AssetLease<T> : IDisposable where T : class
    {
        private readonly T _asset;
        private Action _release;
        private int _disposed;

        public AssetLease(T asset, Action release = null)
        {
            _asset = asset ?? throw new ArgumentNullException(nameof(asset));
            _release = release;
        }

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public T Asset
        {
            get
            {
                if (IsDisposed) throw new ObjectDisposedException(nameof(AssetLease<T>));
                return _asset;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
