using System;
using System.Collections.Generic;
using YooAsset;

namespace LiteFramework.Asset.YooAsset
{
    /// <summary>指定资源包使用的文件系统和运行模式。</summary>
    public enum YooAssetPlayMode
    {
        EditorSimulate,
        Offline,
        Host,
        Web
    }

    /// <summary>配置资源包名称、运行模式、远端地址和下载默认值。</summary>
    public sealed class YooAssetPackageOptions
    {
        public const int DefaultMaxConcurrency = 10;
        public const int DefaultRetryCount = 3;

        public string PackageName { get; set; } = "DefaultPackage";
        public YooAssetPlayMode PlayMode { get; set; } = YooAssetPlayMode.EditorSimulate;
        public string PrimaryCdnUrl { get; set; }
        public string FallbackCdnUrl { get; set; }
        public int TimeoutSeconds { get; set; } = 60;
        public int MaxConcurrency { get; set; } = DefaultMaxConcurrency;
        public int RetryCount { get; set; } = DefaultRetryCount;

        /// <summary>复用已登记的同名资源包，其销毁仍由原调用方负责。</summary>
        public bool AdoptExistingPackage { get; set; }

        /// <summary>联机启动失败时是否尝试加载内置离线清单。</summary>
        public bool FallbackToOfflineOnHostFailure { get; set; } = false;

        internal void Validate()
        {
            if (string.IsNullOrWhiteSpace(PackageName))
                throw new ArgumentException("资源包名称不能为空。", nameof(PackageName));
            if (!Enum.IsDefined(typeof(YooAssetPlayMode), PlayMode))
                throw new ArgumentOutOfRangeException(nameof(PlayMode));
            if (TimeoutSeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(TimeoutSeconds), "资源包操作超时秒数必须大于零。");
            ValidateDownload(MaxConcurrency, RetryCount);
            if (PlayMode == YooAssetPlayMode.Host || PlayMode == YooAssetPlayMode.Web)
            {
                ValidateUrl(PrimaryCdnUrl, nameof(PrimaryCdnUrl));
                if (!string.IsNullOrEmpty(FallbackCdnUrl)) ValidateUrl(FallbackCdnUrl, nameof(FallbackCdnUrl));
            }
        }

        internal static void ValidateDownload(int maxConcurrency, int retryCount)
        {
            if (maxConcurrency <= 0) throw new ArgumentOutOfRangeException(nameof(maxConcurrency));
            if (retryCount < 0) throw new ArgumentOutOfRangeException(nameof(retryCount));
        }

        internal InitializePackageOptions CreateInitializeOptions() => CreateInitializeOptions(PlayMode);

        internal YooAssetPackageOptions Copy() => (YooAssetPackageOptions)MemberwiseClone();

        internal InitializePackageOptions CreateInitializeOptions(YooAssetPlayMode playMode)
        {
            switch (playMode)
            {
                case YooAssetPlayMode.EditorSimulate:
                    var build = EditorSimulateBuildInvoker.Build(PackageName, (int)EBundleType.VirtualAssetBundle);
                    if (string.IsNullOrEmpty(build?.PackageRootDirectory))
                        throw new InvalidOperationException("未取得编辑器模拟构建的资源包目录。");
                    return new EditorSimulateModeOptions
                    {
                        EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(build.PackageRootDirectory)
                    };
                case YooAssetPlayMode.Offline:
                    return new OfflinePlayModeOptions
                    {
                        BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters()
                    };
                case YooAssetPlayMode.Host:
                    return new HostPlayModeOptions
                    {
                        BuiltinFileSystemParameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters(),
                        CacheFileSystemParameters = FileSystemParameters.CreateDefaultSandboxFileSystemParameters(CreateRemoteService())
                    };
                case YooAssetPlayMode.Web:
                    return new WebPlayModeOptions
                    {
                        WebServerFileSystemParameters = FileSystemParameters.CreateDefaultWebServerFileSystemParameters(),
                        WebNetworkFileSystemParameters = FileSystemParameters.CreateDefaultWebNetworkFileSystemParameters(CreateRemoteService())
                    };
                default:
                    throw new ArgumentOutOfRangeException(nameof(PlayMode));
            }
        }

        internal IRemoteService CreateRemoteService() => new CdnRemoteService(PrimaryCdnUrl, FallbackCdnUrl);

        private static void ValidateUrl(string value, string parameter)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0)
                throw new ArgumentException("CDN 地址须为不含查询参数和片段的 HTTP(S) 根地址。", parameter);
        }

        /// <summary>按主备顺序为 YooAsset 生成指定文件的远端地址。</summary>
        private sealed class CdnRemoteService : IRemoteService
        {
            private readonly string _primary;
            private readonly string _fallback;

            public CdnRemoteService(string primary, string fallback)
            {
                _primary = primary.TrimEnd('/');
                _fallback = string.IsNullOrEmpty(fallback) ? null : fallback.TrimEnd('/');
            }

            public IReadOnlyList<string> GetRemoteUrls(string fileName)
            {
                return _fallback == null || _fallback == _primary
                    ? new[] { _primary + "/" + fileName }
                    : new[] { _primary + "/" + fileName, _fallback + "/" + fileName };
            }
        }
    }
}
