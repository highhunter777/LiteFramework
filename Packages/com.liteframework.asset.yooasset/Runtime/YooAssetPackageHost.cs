using System;
using System.Threading;
using System.Threading.Tasks;
using YooAsset;

namespace LiteFramework.Asset.YooAsset
{
    /// <summary>在 Unity 主线程拥有资源包，并协调初始化、版本、清单、下载和销毁步骤。</summary>
    /// <remarks>先关闭使用资源包的适配器，再等待宿主的异步释放完成。</remarks>
    public sealed class YooAssetPackageHost : IAsyncDisposable, IDisposable
    {
        private ResourcePackage _package;
        private Task _active = Task.CompletedTask;
        private Task _dispose;
        private ResourceDownloaderOperation _downloader;
        private int _timeout;
        private int _maxConcurrency;
        private int _retryCount;
        private int _manifestRevision;

        public ResourcePackage Package
        {
            get
            {
                ResourcePackage package = GetInitializedPackage();
                if (!package.PackageValid) throw new InvalidOperationException("须先加载资源包清单。");
                return package;
            }
        }

        public async Task InitializeAsync(YooAssetPackageOptions options, CancellationToken ct = default)
        {
            EnsureIdle();
            if (options == null) throw new ArgumentNullException(nameof(options));
            options.Validate();
            ct.ThrowIfCancellationRequested();
            if (_package != null) throw new InvalidOperationException("资源包已经初始化。");

            string name = options.PackageName;
            if (YooAssets.IsInitialized && YooAssets.ContainsPackage(name))
                throw new InvalidOperationException($"资源包已由其他调用方拥有：{name}。");

            var settings = options.CreateInitializeOptions();
            if (!YooAssets.IsInitialized) YooAssets.Initialize();
            _package = YooAssets.CreatePackage(name);
            _timeout = options.TimeoutSeconds;
            _maxConcurrency = options.MaxConcurrency;
            _retryCount = options.RetryCount;
            try
            {
                var operation = _package.InitializePackageAsync(settings);
                await WaitAsync(operation, ct);
                operation.RequireSuccess("资源包初始化失败");
            }
            catch
            {
                if (_dispose == null)
                {
                    _active = ResetPackageAsync(_active);
                    if (!ct.IsCancellationRequested) await _active;
                }
                throw;
            }
        }

        public async Task<string> RequestVersionAsync(CancellationToken ct = default)
        {
            EnsureIdle();
            var package = GetInitializedPackage();
            ct.ThrowIfCancellationRequested();
            var operation = package.RequestPackageVersionAsync(new RequestPackageVersionOptions(true, _timeout));
            await WaitAsync(operation, ct);
            operation.RequireSuccess("请求资源包版本失败");
            return operation.PackageVersion;
        }

        public async Task UpdateManifestAsync(string version, CancellationToken ct = default)
        {
            EnsureIdle();
            var package = GetInitializedPackage();
            if (string.IsNullOrWhiteSpace(version)) throw new ArgumentException("清单版本不能为空。", nameof(version));
            ct.ThrowIfCancellationRequested();
            _manifestRevision++;
            var operation = package.LoadPackageManifestAsync(new LoadPackageManifestOptions(version, _timeout));
            await WaitAsync(operation, ct);
            operation.RequireSuccess("加载资源包清单失败");
        }

        public PatchDownloadHandle CreatePatchDownload(string[] tags = null)
        {
            ThrowIfDisposed();
            return CreatePatchDownload(tags, _maxConcurrency, _retryCount);
        }

        public PatchDownloadHandle CreatePatchDownload(string[] tags, int maxConcurrency,
            int retryCount = YooAssetPackageOptions.DefaultRetryCount)
        {
            EnsureIdle();
            var package = Package;
            YooAssetPackageOptions.ValidateDownload(maxConcurrency, retryCount);
            var options = tags == null || tags.Length == 0
                ? new ResourceDownloaderOptions(maxConcurrency, retryCount)
                : new ResourceDownloaderOptions(tags, maxConcurrency, retryCount);
            return new PatchDownloadHandle(this, package.CreateResourceDownloader(options), _manifestRevision);
        }

        public PatchDownloadHandle CreatePatchDownload(int maxConcurrency,
            int retryCount = YooAssetPackageOptions.DefaultRetryCount) => CreatePatchDownload(null, maxConcurrency, retryCount);

        public async Task<bool> ClearCacheAsync(CancellationToken ct = default)
        {
            EnsureIdle();
            var package = Package;
            ct.ThrowIfCancellationRequested();
            var operation = package.ClearCacheAsync(new ClearCacheOptions(ClearCacheMethods.ClearUnusedBundleFiles));
            await WaitAsync(operation, ct);
            return operation.Status == EOperationStatus.Succeeded;
        }

        internal Task StartDownload(ResourceDownloaderOperation operation, int revision, CancellationToken ct)
        {
            EnsureIdle();
            if (revision != _manifestRevision) throw new InvalidOperationException("该下载计划对应的清单已更新。");
            ct.ThrowIfCancellationRequested();
            operation.StartDownload();
            _downloader = operation;
            return FinishDownloadAsync(operation, ct);
        }

        private async Task FinishDownloadAsync(ResourceDownloaderOperation operation, CancellationToken ct)
        {
            try { await WaitAsync(operation, ct); }
            finally
            {
                if (!operation.IsDone) operation.CancelDownload();
                if (_downloader == operation) _downloader = null;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (_dispose == null)
            {
                _dispose = ResetPackageAsync(_active);
                if (_downloader != null && !_downloader.IsDone) _downloader.CancelDownload();
            }
            return new ValueTask(_dispose);
        }

        public void Dispose() => ObserveDisposal(DisposeAsync());

        private static async void ObserveDisposal(ValueTask disposal)
        {
            try { await disposal; }
            catch (Exception error) { UnityEngine.Debug.LogException(error); }
        }

        private async Task WaitAsync(AsyncOperationBase operation, CancellationToken ct)
        {
            _active = operation.AsTask(CancellationToken.None);
            await (ct.CanBeCanceled ? operation.AsTask(ct) : _active);
            ct.ThrowIfCancellationRequested();
            ThrowIfDisposed();
        }

        private async Task ResetPackageAsync(Task active)
        {
            await active;
            if (_package == null) return;
            var operation = _package.DestroyPackageAsync();
            await operation.AsTask(CancellationToken.None);
            operation.RequireSuccess("销毁资源包失败");
            YooAssets.RemovePackage(_package.PackageName);
            _package = null;
        }

        private ResourcePackage GetInitializedPackage()
        {
            ThrowIfDisposed();
            if (_package == null || _package.InitializeStatus != EOperationStatus.Succeeded)
                throw new InvalidOperationException("资源包尚未完成初始化。");
            return _package;
        }

        private void EnsureIdle()
        {
            ThrowIfDisposed();
            if (!_active.IsCompleted) throw new InvalidOperationException("资源包已有操作正在收尾。");
            if (_active.IsFaulted) _active.GetAwaiter().GetResult();
        }

        private void ThrowIfDisposed()
        {
            if (_dispose != null) throw new ObjectDisposedException(nameof(YooAssetPackageHost));
        }
    }
}
