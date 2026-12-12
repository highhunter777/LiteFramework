using LiteFramework.Core.Asset;

namespace LiteFramework.HotUpdate.HybridClr
{
    /// <summary>配置运行时热更清单、程序集资源地址前缀和入口类型。</summary>
    public sealed class HotUpdateOptions
    {
        public AssetKey ManifestKey { get; set; } = new AssetKey(HotUpdateManifest.DefaultFileName);
        public string AotMetadataPrefix { get; set; } = "AOT";
        public string HotUpdatePrefix { get; set; } = "HotUpdate";
        public bool VerifySha256 { get; set; } = true;
        public string EntryTypeName { get; set; }
    }
}
