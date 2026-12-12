using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Errors;
using LiteFramework.Localization.Core;
using LiteFramework.Localization.Core.Contracts;
using UnityEngine;

namespace LiteFramework.Localization.Unity
{
    /// <summary>从资源服务读取语言 JSON，解析前归还资源租约。</summary>
    public sealed class AssetLocalizationSource : ILocalizationSource
    {
        private readonly IAssetService _assets;
        private readonly string _addressTemplate;
        private readonly JsonLocalizationSource _json;

        public AssetLocalizationSource(IAssetService assets, string addressTemplate = "Localization/{0}")
        {
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            _addressTemplate = addressTemplate ?? throw new ArgumentNullException(nameof(addressTemplate));
            _ = string.Format(CultureInfo.InvariantCulture, _addressTemplate, string.Empty);
            _json = new JsonLocalizationSource(LoadTextAsync);
        }

        public ValueTask<IReadOnlyDictionary<string, string>> LoadAsync(string locale, CancellationToken ct) =>
            _json.LoadAsync(locale, ct);

        private async ValueTask<string> LoadTextAsync(string locale, CancellationToken ct)
        {
            string address = string.Format(CultureInfo.InvariantCulture, _addressTemplate, locale);
            try
            {
                using AssetLease<TextAsset> lease = await _assets.LoadAsync<TextAsset>(new AssetKey(address), ct);
                return lease.Asset.text;
            }
            catch (LiteException error) when (error.Code == AssetErrorCodes.NotFound)
            {
                return null;
            }
        }
    }
}
