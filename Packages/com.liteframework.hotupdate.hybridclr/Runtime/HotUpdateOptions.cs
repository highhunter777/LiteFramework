using System.Collections.Generic;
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

        /// <summary>按优先级排列的本地回滚槽目录。</summary>
        public IReadOnlyList<string> FallbackDiskSlotDirectories { get; set; }

        /// <summary>本地回滚使用的公共 AOT 元数据目录，留空时使用各槽目录。</summary>
        public string FallbackAotMetadataDirectory { get; set; }
    }
}
