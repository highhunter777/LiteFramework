using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using YooAsset;

namespace LiteFramework.Asset.YooAsset
{
    /// <summary>描述一次补丁下载的文件数、字节数和归一化进度。</summary>
    public readonly struct PatchDownloadProgress
    {
        public PatchDownloadProgress(int totalDownloadCount, int currentDownloadCount, long totalDownloadBytes,
            long currentDownloadBytes, float progress)
        {
            TotalDownloadCount = totalDownloadCount;
            CurrentDownloadCount = currentDownloadCount;
            TotalDownloadBytes = totalDownloadBytes;
            CurrentDownloadBytes = currentDownloadBytes;
            Progress = Mathf.Clamp01(progress);
        }

        public int TotalDownloadCount { get; }
        public int CurrentDownloadCount { get; }
        public long TotalDownloadBytes { get; }
        public long CurrentDownloadBytes { get; }
        public float Progress { get; }
    }

    /// <summary>先提供下载规模，再按业务选择启动一次可取消的补丁下载。</summary>
    public sealed class PatchDownloadHandle
    {
        private readonly YooAssetPackageHost _host;
        private readonly ResourceDownloaderOperation _operation;
        private readonly int _revision;
        private bool _started;

        internal PatchDownloadHandle(YooAssetPackageHost host, ResourceDownloaderOperation operation, int revision)
        {
            _host = host;
            _operation = operation;
            _revision = revision;
        }

        public int TotalDownloadCount => _operation.TotalDownloadCount;
        public long TotalDownloadBytes => _operation.TotalDownloadBytes;
        public bool HasDownloads => TotalDownloadCount > 0;

        public async Task DownloadAsync(IProgress<PatchDownloadProgress> progress = null, CancellationToken ct = default)
        {
            if (_started) throw new InvalidOperationException("同一下载计划只能启动一次。");
            ct.ThrowIfCancellationRequested();

            Exception progressError = null;
            void Report(PatchDownloadProgress value)
            {
                if (progressError != null) return;
                try { progress?.Report(value); }
                catch (Exception error) { progressError ??= error; }
            }
            void OnProgress(DownloadProgressChangedEventArgs args) =>
                Report(new PatchDownloadProgress(args.TotalDownloadCount, args.CurrentDownloadCount,
                    args.TotalDownloadBytes, args.CurrentDownloadBytes, args.Progress));

            _operation.DownloadProgressChanged += OnProgress;
            try
            {
                Task download = _host.StartDownload(_operation, _revision, ct);
                _started = true;
                Report(new PatchDownloadProgress(TotalDownloadCount, 0, TotalDownloadBytes, 0, 0f));
                await download;
                _operation.RequireSuccess("补丁下载失败");
                Report(new PatchDownloadProgress(TotalDownloadCount, TotalDownloadCount, TotalDownloadBytes,
                    TotalDownloadBytes, 1f));
                if (progressError != null) throw new InvalidOperationException("补丁下载进度回调失败。", progressError);
            }
            finally { _operation.DownloadProgressChanged -= OnProgress; }
        }
    }
}
