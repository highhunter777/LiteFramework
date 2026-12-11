// Responsibility: Defines asset loading and leased asset ownership.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;

namespace LiteFramework.Contracts.Asset
{
    public static class AssetErrorCodes
    {
        public static readonly ErrorCode NotFound = new ErrorCode("asset.not-found");
    }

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

    public interface IAssetService
    {
        ValueTask<AssetLease<T>> LoadAsync<T>(string key, CancellationToken ct = default) where T : class;
        ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(string key, CancellationToken ct = default) where T : class;
        void ReleaseAll();
    }
}
