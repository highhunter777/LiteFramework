using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Errors;
using UnityEngine;
using YooAsset;

namespace LiteFramework.Asset.YooAsset
{
    /// <summary>通过 YooAsset 加载 Unity 资源，并以共享租约管理底层句柄。</summary>
    public sealed class YooAssetAssetService : IAssetService, IDisposable
    {
        private readonly YooAssetPackageHost _host;
        private readonly SharedLoadCoordinator<(string Location, Type AssetType), AssetHandle> _loads;
        private bool _disposed;

        public YooAssetAssetService(YooAssetPackageHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _loads = new SharedLoadCoordinator<(string, Type), AssetHandle>(LoadHandleAsync,
                (_, handle) => Release(handle), Debug.LogException);
        }

        public async ValueTask<AssetLease<T>> LoadAsync<T>(string key, CancellationToken ct = default) where T : class
        {
            if (_disposed) throw new ObjectDisposedException(nameof(YooAssetAssetService));
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("资源地址不能为空。", nameof(key));
            if (!typeof(UnityEngine.Object).IsAssignableFrom(typeof(T)))
                throw new ArgumentException("资源类型须继承 UnityEngine.Object。");

            var shared = await _loads.AcquireAsync((key, typeof(T)), ct);
            if (shared.Asset.AssetObject is T asset) return new AssetLease<T>(asset, shared.Dispose);
            shared.Dispose();
            throw new LiteException(AssetErrorCodes.NotFound, $"资源类型与请求不匹配：{key}。", kind: ErrorKind.NotFound);
        }

        public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(string key,
            CancellationToken ct = default) where T : class
        {
            try { return (true, await LoadAsync<T>(key, ct)); }
            catch (LiteException error) when (error.Code == AssetErrorCodes.NotFound) { return (false, null); }
        }

        public void ReleaseAll() => Dispose();

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _loads.Dispose();
        }

        private async Task<AssetHandle> LoadHandleAsync((string Location, Type AssetType) key, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var package = _host.Package;
            var info = package.GetAssetInfo(key.Location, key.AssetType);
            if (!info.IsValid)
                throw new LiteException(AssetErrorCodes.NotFound, $"资源不可用：{key.Location}。{info.Error}", kind: ErrorKind.NotFound);

            var handle = package.LoadAssetAsync(info);
            try
            {
                await handle.AsTask(ct);
                ct.ThrowIfCancellationRequested();
                if (handle.Status != EOperationStatus.Succeeded)
                    throw new LiteException(new ErrorCode("yooasset.asset-load-failed"),
                        $"资源加载失败：{key.Location}。{handle.Error}", kind: ErrorKind.Unavailable);
                return handle;
            }
            catch
            {
                Release(handle);
                throw;
            }
        }

        private static void Release(AssetHandle handle)
        {
            if (handle.IsValid) handle.Release();
        }
    }
}
