using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Errors;
using LiteFramework.Localization.Core;
using NUnit.Framework;
using UnityEngine;

namespace LiteFramework.Localization.Unity.Tests
{
    /// <summary>验证系统语言映射及资源词表的读取和回退。</summary>
    public sealed class LocalizationAdapterTests
    {
        private static readonly AssetKey EnglishKey = new AssetKey("Localization/en");

        [TestCase(SystemLanguage.ChineseSimplified, "zh-CN")]
        [TestCase(SystemLanguage.ChineseTraditional, "zh-TW")]
        [TestCase(SystemLanguage.English, "en-US")]
        [TestCase(SystemLanguage.Japanese, "ja-JP")]
        [TestCase(SystemLanguage.Korean, "ko-KR")]
        [TestCase(SystemLanguage.Unknown, "fr-CA")]
        public void MapsSystemLanguage(SystemLanguage language, string expected) =>
            Assert.That(SystemLanguageMapper.Map(language, "FR-ca"), Is.EqualTo(expected));

        [Test]
        public void MissingAssetFallsBackAndReleasesFoundLease()
        {
            var assets = new TestAssets();
            var service = new LocalizationService(new AssetLocalizationSource(assets), "en");
            service.SetLocaleAsync("fr-CA").GetAwaiter().GetResult();

            Assert.That(service.CurrentLocale, Is.EqualTo("fr-CA"));
            Assert.That(service.Get("hello"), Is.EqualTo("Hello"));
            Assert.That(assets.Requests, Is.EqualTo(new[] { new AssetKey("Localization/fr-CA"), new AssetKey("Localization/fr"), EnglishKey }));
            Assert.That(assets.Releases, Is.EqualTo(1));
        }

        [Test]
        public void MalformedJsonReleasesLeaseBeforeReportingFailure()
        {
            var assets = new TestAssets { Json = "{\"broken\":null}" };
            var source = new AssetLocalizationSource(assets);
            Assert.Throws<FormatException>(() => source.LoadAsync("en", default).GetAwaiter().GetResult());
            Assert.That(assets.Releases, Is.EqualTo(1));
        }

        private sealed class TestAssets : IAssetService
        {
            public string Json { get; set; } = "{\"hello\":\"Hello\"}";
            public List<AssetKey> Requests { get; } = new();
            public int Releases { get; private set; }

            public ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
            {
                Requests.Add(key);
                if (key != EnglishKey) throw new LiteException(AssetErrorCodes.NotFound, key.Value);
                var asset = new TextAsset(Json);
                return new ValueTask<AssetLease<T>>(new AssetLease<T>(asset as T, () =>
                {
                    Releases++;
                    UnityEngine.Object.DestroyImmediate(asset);
                }));
            }

            public ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default)
                where T : class => throw new NotSupportedException();

            public void ReleaseAll() => throw new NotSupportedException();
        }
    }
}
