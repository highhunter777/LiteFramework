using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;
using UnityEngine;
using YooAsset;

namespace LiteFramework.Asset.YooAsset
{
    /// <summary>在 Unity 主线程管理资源包的初始化、版本、清单、下载和销毁。</summary>
    /// <remarks>先关闭使用资源包的适配器，再等待宿主的异步释放完成。</remarks>
    public sealed class YooAssetPackageHost : IAsyncDisposable, IDisposable
    {
        private readonly Func<YooAssetPackageOptions, YooAssetPlayMode, InitializePackageOptions> _createInitializeOptions;
        private ResourcePackage _package;
        private Task _active = Task.CompletedTask;
        private Task _dispose;
        private ResourceDownloaderOperation _downloader;
        private int _timeout;
        private int _maxConcurrency;
        private int _retryCount;
        private int _manifestRevision;
        private bool _isQuitting;
        private bool _isComposing;

        public YooAssetPackageHost() : this((options, mode) => options.CreateInitializeOptions(mode)) { }

        internal YooAssetPackageHost(Func<YooAssetPackageOptions, YooAssetPlayMode, InitializePackageOptions> createInitializeOptions)
            => _createInitializeOptions = createInitializeOptions;

        /// <summary>最近成功初始化的资源包模式。</summary>
        public YooAssetPlayMode ActivePlayMode { get; private set; }

        /// <summary>最近一次完整启动是否通过内置离线清单完成。</summary>
        public bool UsedOfflineFallback { get; private set; }

        /// <summary>当前宿主是否负责销毁资源包。</summary>
        public bool OwnsPackage { get; private set; }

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
            ValidateStart(options, ct);
            _isComposing = true;
            try { await InitializePackageAsync(options, options.PlayMode, ct); }
            catch
            {
                await CleanFailedStartAsync(ct);
                throw;
            }
            finally { _isComposing = false; }
        }

        /// <summary>完成资源包初始化、版本请求和清单加载，可在联机失败时回落到离线包。</summary>
        public async Task<string> InitializeAndUpdateManifestAsync(YooAssetPackageOptions options, CancellationToken ct = default)
        {
            ValidateStart(options, ct);
            options = options.Copy();
            YooAssetPlayMode mode = options.PlayMode;
            bool allowFallback = mode == YooAssetPlayMode.Host && options.FallbackToOfflineOnHostFailure;
            _isComposing = true;
            try
            {
                try { return await StartWithManifestAsync(options, mode, ct); }
                catch (LiteException error) when (allowFallback && OwnsPackage && error.Code == YooAssetOperationExtensions.OperationFailed &&
                    !ct.IsCancellationRequested && _dispose == null && !IsQuitting)
                {
                    _active = ResetPackageAsync(_active);
                    await _active;
                    ThrowIfDisposed();
                    ct.ThrowIfCancellationRequested();
                    if (IsQuitting) throw;
                    Debug.LogWarning($"联机资源包启动失败，将尝试内置离线包。{error.Message}");
                    string version = await StartWithManifestAsync(options, YooAssetPlayMode.Offline, ct);
                    UsedOfflineFallback = true;
                    return version;
                }
            }
            catch
            {
                await CleanFailedStartAsync(ct);
                throw;
            }
            finally { _isComposing = false; }
        }

        private async Task<string> StartWithManifestAsync(YooAssetPackageOptions options, YooAssetPlayMode mode, CancellationToken ct)
        {
            await InitializePackageAsync(options, mode, ct);
            if (!OwnsPackage && _package.PackageValid) return _package.GetPackageVersion();
            string version = await RequestVersionCoreAsync(ct);
            await UpdateManifestCoreAsync(version, ct);
            return version;
        }

        private async Task InitializePackageAsync(YooAssetPackageOptions options, YooAssetPlayMode mode, CancellationToken ct)
        {
            if (!YooAssets.IsInitialized) YooAssets.Initialize();
            _timeout = options.TimeoutSeconds;
            _maxConcurrency = options.MaxConcurrency;
            _retryCount = options.RetryCount;

            if (options.AdoptExistingPackage && YooAssets.TryGetPackage(options.PackageName, out var existing))
            {
                _package = existing;
                if (existing.InitializeStatus == EOperationStatus.Succeeded)
                {
                    ActivePlayMode = mode;
                    return;
                }
            }

            var settings = _createInitializeOptions(options, mode);
            if (_package == null)
            {
                _package = YooAssets.CreatePackage(options.PackageName);
                OwnsPackage = true;
            }

            var operation = _package.InitializePackageAsync(settings);
            await WaitAsync(operation, ct);
            operation.RequireSuccess("资源包初始化失败");
            ActivePlayMode = mode;
        }

        private async Task CleanFailedStartAsync(CancellationToken ct)
        {
            if (_dispose != null || _package == null) return;
            _active = ResetPackageAsync(_active);
            if (!ct.IsCancellationRequested) await _active;
        }

        public async Task<string> RequestVersionAsync(CancellationToken ct = default)
        {
            EnsureIdle();
            return await RequestVersionCoreAsync(ct);
        }

        private async Task<string> RequestVersionCoreAsync(CancellationToken ct)
        {
            var package = GetInitializedPackage();
            ct.ThrowIfCancellationRequested();
            var operation = package.RequestPackageVersionAsync(new RequestPackageVersionOptions(true, _timeout));
            await WaitAsync(operation, ct);
            operation.RequireSuccess("请求资源包版本失败");
            if (string.IsNullOrWhiteSpace(operation.PackageVersion))
                throw new LiteException(YooAssetOperationExtensions.OperationFailed, "资源包版本为空。", kind: ErrorKind.Unavailable);
            return operation.PackageVersion;
        }

        public async Task UpdateManifestAsync(string version, CancellationToken ct = default)
        {
            EnsureIdle();
            await UpdateManifestCoreAsync(version, ct);
        }

        private async Task UpdateManifestCoreAsync(string version, CancellationToken ct)
        {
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

        public Task<bool> ClearCacheAsync(CancellationToken ct = default) => ClearCacheAsync(false, ct);

        /// <summary>清理未使用的 Bundle，或清理全部缓存 Bundle 和清单。</summary>
        public async Task<bool> ClearCacheAsync(bool clearAll, CancellationToken ct = default)
        {
            EnsureIdle();
            var package = clearAll ? GetInitializedPackage() : Package;
            _isComposing = true;
            try
            {
                if (!clearAll) return await ClearCacheCoreAsync(package, ClearCacheMethods.ClearUnusedBundleFiles, ct);
                bool bundlesCleared = await ClearCacheCoreAsync(package, ClearCacheMethods.ClearAllBundleFiles, ct);
                bool manifestsCleared = await ClearCacheCoreAsync(package, ClearCacheMethods.ClearAllManifestFiles, ct);
                return bundlesCleared && manifestsCleared;
            }
            finally { _isComposing = false; }
        }

        private async Task<bool> ClearCacheCoreAsync(ResourcePackage package, string method, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var operation = package.ClearCacheAsync(new ClearCacheOptions(method));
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
                if (!IsQuitting && _downloader != null && !_downloader.IsDone) _downloader.CancelDownload();
            }
            return new ValueTask(_dispose);
        }

        public void Dispose() => ObserveDisposal(DisposeAsync());

        /// <summary>进入应用退出流程，释放宿主时保留资源包供最后几帧使用。</summary>
        public void MarkApplicationQuitting() => _isQuitting = true;

        /// <summary>当前是否已进入应用退出流程。</summary>
        internal bool IsQuitting => _isQuitting || Application.exitCancellationToken.IsCancellationRequested;

        private static async void ObserveDisposal(ValueTask disposal)
        {
            try { await disposal; }
            catch (Exception error) { Debug.LogException(error); }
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
            if (IsQuitting) return;
            await active;
            ResourcePackage package = _package;
            if (IsQuitting || package == null) return;
            if (OwnsPackage && IsRegistered(package))
            {
                var operation = package.DestroyPackageAsync();
                await operation.AsTask(CancellationToken.None);
                if (!IsQuitting && IsRegistered(package))
                {
                    operation.RequireSuccess("销毁资源包失败");
                    YooAssets.RemovePackage(package.PackageName);
                }
            }

            _package = null;
            OwnsPackage = false;
        }

        private static bool IsRegistered(ResourcePackage package) =>
            YooAssets.IsInitialized && YooAssets.TryGetPackage(package.PackageName, out var current) &&
            ReferenceEquals(current, package);

        private void ValidateStart(YooAssetPackageOptions options, CancellationToken ct)
        {
            EnsureIdle();
            if (options == null) throw new ArgumentNullException(nameof(options));
            options.Validate();
            ct.ThrowIfCancellationRequested();
            if (_package != null) throw new InvalidOperationException("资源包已经初始化。");
            if (!options.AdoptExistingPackage && YooAssets.IsInitialized && YooAssets.ContainsPackage(options.PackageName))
                throw new InvalidOperationException($"资源包已由其他调用方拥有：{options.PackageName}。");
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
            if (_isComposing || !_active.IsCompleted) throw new InvalidOperationException("资源包已有操作正在收尾。");
            if (_active.IsFaulted) _active.GetAwaiter().GetResult();
        }

        private void ThrowIfDisposed()
        {
            if (_dispose != null) throw new ObjectDisposedException(nameof(YooAssetPackageHost));
        }
    }
}
