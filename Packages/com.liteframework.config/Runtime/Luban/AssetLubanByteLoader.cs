using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using UnityEngine;

namespace LiteFramework.Config.Luban
{
    /// <summary>从文本资源复制配置字节，并在读取后归还租约。</summary>
    public sealed class AssetLubanByteLoader : ILubanByteLoader
    {
        private readonly IAssetService _assets;
        private readonly string _addressTemplate;

        public AssetLubanByteLoader(IAssetService assets, string addressTemplate = "Config/{0}")
        {
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            _addressTemplate = addressTemplate ?? throw new ArgumentNullException(nameof(addressTemplate));
            _ = string.Format(CultureInfo.InvariantCulture, _addressTemplate, string.Empty);
        }

        public async ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct)
        {
            LubanConfigOptions.ValidateTableName(tableName);
            ct.ThrowIfCancellationRequested();
            string address = string.Format(CultureInfo.InvariantCulture, _addressTemplate, tableName);
            using AssetLease<TextAsset> lease = await _assets.LoadAsync<TextAsset>(new AssetKey(address), ct);
            ct.ThrowIfCancellationRequested();
            // TextAsset.bytes 返回独立的托管数组。
            return lease.Asset.bytes;
        }
    }
}
