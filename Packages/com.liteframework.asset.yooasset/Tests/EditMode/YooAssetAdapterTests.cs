using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using NUnit.Framework;
using UnityEngine.TestTools;
using YooAsset;

namespace LiteFramework.Asset.YooAsset.Tests
{
    /// <summary>验证资源包配置、显式阶段与 YooAsset 完成事件的取消桥接。</summary>
    public sealed class YooAssetAdapterTests
    {
        [Test]
        public void HostAndWebCreateTheirOwnFileSystems()
        {
            const string primary = "https://primary.example/content/";
            const string fallback = "https://fallback.example/content";
            var options = new YooAssetPackageOptions { PlayMode = YooAssetPlayMode.Host, PrimaryCdnUrl = primary, FallbackCdnUrl = fallback };
            options.Validate();
            Assert.That(options.CreateInitializeOptions(), Is.TypeOf<HostPlayModeOptions>());
            Assert.That(options.CreateRemoteService().GetRemoteUrls("package.version"), Is.EqualTo(new[]
            {
                primary + "package.version", fallback + "/package.version"
            }));

            options.PlayMode = YooAssetPlayMode.Web;
            options.Validate();
            Assert.That(options.CreateInitializeOptions(), Is.TypeOf<WebPlayModeOptions>());

            options.PlayMode = YooAssetPlayMode.Offline;
            options.PrimaryCdnUrl = null;
            options.Validate();
            Assert.That(options.CreateInitializeOptions(), Is.TypeOf<OfflinePlayModeOptions>());
        }

        [TestCase(YooAssetPlayMode.Host, null)]
        [TestCase(YooAssetPlayMode.Web, "ftp://example.net/content")]
        [TestCase(YooAssetPlayMode.Host, "https://example.net/content?token=value")]
        public void RemoteModesRejectInvalidPrimaryUrl(YooAssetPlayMode mode, string url)
        {
            var options = new YooAssetPackageOptions { PlayMode = mode, PrimaryCdnUrl = url };
            Assert.Throws<ArgumentException>(() => options.Validate());
        }

        [Test]
        public void OptionsRejectInvalidLimitsAndMode()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new YooAssetPackageOptions { TimeoutSeconds = 0 }.Validate());
            Assert.Throws<ArgumentOutOfRangeException>(() => new YooAssetPackageOptions { MaxConcurrency = 0 }.Validate());
            Assert.Throws<ArgumentOutOfRangeException>(() => new YooAssetPackageOptions { RetryCount = -1 }.Validate());
            Assert.Throws<ArgumentOutOfRangeException>(() => new YooAssetPackageOptions { PlayMode = (YooAssetPlayMode)100 }.Validate());
        }

        [Test]
        public void HostRequiresInitializationAndRejectsUseAfterDisposal()
        {
            var host = new YooAssetPackageHost();
            Assert.Throws<InvalidOperationException>(() => _ = host.Package);
            Assert.Throws<InvalidOperationException>(() => host.CreatePatchDownload());
            Assert.Throws<InvalidOperationException>(() => host.RequestVersionAsync().GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => host.UpdateManifestAsync("1.0").GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => host.ClearCacheAsync().GetAwaiter().GetResult());
            host.Dispose();
            Assert.That(host.DisposeAsync().IsCompletedSuccessfully, Is.True);
            Assert.Throws<ObjectDisposedException>(() => _ = host.Package);
            Assert.Throws<ObjectDisposedException>(() => host.CreatePatchDownload());
            Assert.Throws<ObjectDisposedException>(() => host.InitializeAsync(new YooAssetPackageOptions()).GetAwaiter().GetResult());
        }

        [Test]
        public void ServicesRejectProgrammerErrorsAndUseAfterRelease()
        {
            using var host = new YooAssetPackageHost();
            using var assets = new YooAssetAssetService(host);
            using var scenes = new YooAssetSceneService(host);
            Assert.Throws<ArgumentException>(() => assets.LoadAsync<object>(new AssetKey("a")).GetAwaiter().GetResult());
            Assert.Throws<ArgumentException>(() => assets.LoadAsync<UnityEngine.TextAsset>(AssetKey.Empty).GetAwaiter().GetResult());
            Assert.Throws<ArgumentException>(() => scenes.LoadSingleAsync(AssetKey.Empty));
            assets.ReleaseAll();
            scenes.ReleaseAll();
            Assert.Throws<ObjectDisposedException>(() => assets.TryLoadAsync<UnityEngine.TextAsset>(new AssetKey("a")).GetAwaiter().GetResult());
            Assert.Throws<ObjectDisposedException>(() => scenes.LoadAdditiveAsync(new AssetKey("a")));
        }

        [UnityTest]
        public IEnumerator WaitCancelsBeforeUnderlyingOperationAndDetachesCallback()
        {
            using var cancellation = new CancellationTokenSource();
            Action<int> completed = null;
            Task wait = YooAssetOperationExtensions.Observe<int>(handler => completed += handler,
                handler => completed -= handler, cancellation.Token);
            Assert.That(wait.IsCompleted, Is.False);
            Assert.That(completed, Is.Not.Null);
            cancellation.Cancel();
            while (!wait.IsCompleted) yield return null;
            Assert.That(wait.IsCanceled, Is.True);
            Assert.That(completed, Is.Null);
        }

        [UnityTest]
        public IEnumerator CompletedOperationWinsSubsequentCancellation()
        {
            using var cancellation = new CancellationTokenSource();
            Action<int> completed = null;
            Task wait = YooAssetOperationExtensions.Observe<int>(handler => completed += handler,
                handler => completed -= handler, cancellation.Token);
            completed(0);
            cancellation.Cancel();
            while (!wait.IsCompleted) yield return null;
            Assert.That(wait.IsCompletedSuccessfully, Is.True);
            Assert.That(completed, Is.Null);
        }

        [Test]
        public void PreCanceledWaitAvoidsSubscription()
        {
            Task wait = YooAssetOperationExtensions.Observe<int>(_ => Assert.Fail("不应订阅完成事件。"),
                _ => Assert.Fail("不应退订完成事件。"), new CancellationToken(true));
            Assert.That(wait.IsCanceled, Is.True);
        }

        [Test]
        public void PatchProgressClampsNormalizedValue()
        {
            var progress = new PatchDownloadProgress(5, 2, 50, 20, 1.1f);
            Assert.That(progress.TotalDownloadCount, Is.EqualTo(5));
            Assert.That(progress.CurrentDownloadCount, Is.EqualTo(2));
            Assert.That(progress.TotalDownloadBytes, Is.EqualTo(50));
            Assert.That(progress.CurrentDownloadBytes, Is.EqualTo(20));
            Assert.That(progress.Progress, Is.EqualTo(1f));
        }
    }
}
