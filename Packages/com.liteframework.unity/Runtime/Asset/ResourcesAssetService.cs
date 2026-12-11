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
        private readonly SharedLoadCoordinator<(string Key, Type AssetType), UnityObject> _loads;

        public ResourcesAssetService()
        {
            _loads = new SharedLoadCoordinator<(string, Type), UnityObject>(LoadAssetAsync, ReleaseAsset, Debug.LogException);
        }

        public async ValueTask<AssetLease<T>> LoadAsync<T>(string key, CancellationToken ct = default) where T : class
        {
            Type type = typeof(T);
            if (!typeof(UnityObject).IsAssignableFrom(type))
                throw new ArgumentException($"Resources assets must derive from {nameof(UnityObject)}.");
            string path = new SafeRelativePath(key).Value;
            var shared = await _loads.AcquireAsync((path, type), ct);
            return new AssetLease<T>((T)(object)shared.Asset, shared.Dispose);
        }

        public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(string key, CancellationToken ct = default) where T : class
        {
            try { return (true, await LoadAsync<T>(key, ct)); }
            catch (LiteException error) when (error.Code == AssetErrorCodes.NotFound) { return (false, null); }
        }

        public void ReleaseAll() => _loads.Dispose();
        public void Dispose() => ReleaseAll();

        private static Task<UnityObject> LoadAssetAsync((string Key, Type AssetType) key, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var request = Resources.LoadAsync(key.Key, key.AssetType);
            var completion = new TaskCompletionSource<UnityObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            request.completed += _ => completion.TrySetResult(request.asset);
            return completion.Task;
        }

        private static void ReleaseAsset((string Key, Type AssetType) key, UnityObject asset)
        {
            if (asset != null && !(asset is GameObject) && !(asset is Component))
                Resources.UnloadAsset(asset);
        }
    }
}
