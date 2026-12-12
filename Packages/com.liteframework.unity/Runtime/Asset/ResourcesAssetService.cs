using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Vfs;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace LiteFramework.Unity.Asset
{
    /// <summary>
    /// 通过 Unity Resources 加载资产并按租约管理共享引用。
    /// </summary>
    public sealed class ResourcesAssetService : IAssetService, IDisposable
    {
        private readonly SharedLoadCoordinator<(AssetKey Key, Type AssetType), UnityObject> _loads;

        private bool _disposed;

        public ResourcesAssetService()
        {
            _loads = new SharedLoadCoordinator<(AssetKey, Type), UnityObject>(LoadAssetAsync, ReleaseAsset, Debug.LogException);
        }

        public async ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ResourcesAssetService));
            if (!key.IsValid) throw new ArgumentException("资源地址不能为空。", nameof(key));
            Type type = typeof(T);
            if (!typeof(UnityObject).IsAssignableFrom(type))
                throw new ArgumentException($"Resources assets must derive from {nameof(UnityObject)}.");
            var path = new AssetKey(new SafeRelativePath(key.Value).Value);
            var shared = await _loads.AcquireAsync((path, type), ct);
            return new AssetLease<T>((T)(object)shared.Asset, shared.Dispose);
        }

        public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
        {
            try { return (true, await LoadAsync<T>(key, ct)); }
            catch (LiteException error) when (error.Code == AssetErrorCodes.NotFound) { return (false, null); }
        }

        public void ReleaseAll()
        {
            if (_disposed) return;
            _disposed = true;
            _loads.Dispose();
        }
        public void Dispose() => ReleaseAll();

        private static Task<UnityObject> LoadAssetAsync((AssetKey Key, Type AssetType) key, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var request = Resources.LoadAsync(key.Key.Value, key.AssetType);
            var completion = new TaskCompletionSource<UnityObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            request.completed += _ => completion.TrySetResult(request.asset);
            return completion.Task;
        }

        private static void ReleaseAsset((AssetKey Key, Type AssetType) key, UnityObject asset)
        {
            if (asset != null && !(asset is GameObject) && !(asset is Component))
                Resources.UnloadAsset(asset);
        }
    }
}
