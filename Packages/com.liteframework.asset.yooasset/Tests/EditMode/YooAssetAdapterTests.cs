using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Errors;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using YooAsset;

namespace LiteFramework.Asset.YooAsset.Tests
{
    /// <summary>验证资源包配置、离线回落、退出保留与取消桥接。</summary>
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
        public void OfflineFallbackIsOptInAndDoesNotBypassValidationOrCancellation()
        {
            using var host = new YooAssetPackageHost();
            var options = new YooAssetPackageOptions { PlayMode = YooAssetPlayMode.Host };
            Assert.That(options.FallbackToOfflineOnHostFailure, Is.False);
            options.FallbackToOfflineOnHostFailure = true;
            Assert.Throws<ArgumentException>(() => host.InitializeAndUpdateManifestAsync(options).GetAwaiter().GetResult());

            options.PrimaryCdnUrl = "https://example.net/content";
            Assert.Catch<OperationCanceledException>(() =>
                host.InitializeAndUpdateManifestAsync(options, new CancellationToken(true)).GetAwaiter().GetResult());
            Assert.That(host.UsedOfflineFallback, Is.False);
        }

        [UnityTest]
        public IEnumerator HostFailureFallsBackToOfflineAndQuittingPreservesThePackage()
        {
            yield return new EnterPlayMode();
            Task test = CheckOfflineFallbackAsync();
            while (!test.IsCompleted) yield return null;
            Exception failure = null;
            try { test.GetAwaiter().GetResult(); }
            catch (Exception error) { failure = error; }
            yield return new ExitPlayMode();
            if (failure != null) throw failure;
        }

        private static async Task CheckOfflineFallbackAsync()
        {
            string root = Path.GetFullPath(Path.Combine("Artifacts", "LiteFrameworkTests", Guid.NewGuid().ToString("N")));
            string builtin = Path.Combine(root, "Builtin");
            string cache = Path.Combine(root, "Cache");
            Directory.CreateDirectory(builtin);
            const string version = "1.0.0";
            var options = new YooAssetPackageOptions
            {
                PackageName = "Phase0-" + Guid.NewGuid().ToString("N"),
                PlayMode = YooAssetPlayMode.Host,
                PrimaryCdnUrl = "http://127.0.0.1:1",
                TimeoutSeconds = 1,
                FallbackToOfflineOnHostFailure = true
            };
            var host = new YooAssetPackageHost((settings, mode) =>
            {
                var parameters = FileSystemParameters.CreateDefaultBuiltinFileSystemParameters(builtin);
                parameters.AddParameter(EFileSystemParameter.UnpackFileSystemRoot, cache);
                if (mode == YooAssetPlayMode.Offline)
                    return new OfflinePlayModeOptions { BuiltinFileSystemParameters = parameters };
                return new HostPlayModeOptions
                {
                    BuiltinFileSystemParameters = parameters,
                    CacheFileSystemParameters = FileSystemParameters.CreateDefaultSandboxFileSystemParameters(settings.CreateRemoteService(), cache)
                };
            });
            bool previousIgnoreFailingLogs = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                WriteBuiltinPackage(builtin, options.PackageName, version);
                string loadedVersion = await host.InitializeAndUpdateManifestAsync(options);
                Assert.That(loadedVersion, Is.EqualTo(version));
                Assert.That(host.ActivePlayMode, Is.EqualTo(YooAssetPlayMode.Offline));
                Assert.That(host.UsedOfflineFallback, Is.True);

                string staleManifest = Path.Combine(cache, "ManifestFiles", "stale.bytes");
                Directory.CreateDirectory(Path.GetDirectoryName(staleManifest));
                File.WriteAllText(staleManifest, "旧清单");
                Assert.That(await host.ClearCacheAsync(clearAll: true), Is.True);
                Assert.That(Directory.Exists(Path.GetDirectoryName(staleManifest)), Is.True);

                ResourcePackage package = host.Package;
                host.MarkApplicationQuitting();
                await host.DisposeAsync();
                Assert.That(YooAssets.TryGetPackage(options.PackageName, out var retained), Is.True);
                Assert.That(retained, Is.SameAs(package));
            }
            finally
            {
                YooAssets.Destroy();
                LogAssert.ignoreFailingMessages = previousIgnoreFailingLogs;
                Directory.Delete(root, true);
            }
        }

        private static void WriteBuiltinPackage(string directory, string packageName, string version)
        {
            // 调用 YooAsset 序列化器生成空包，避免复制其二进制格式。
            Assembly assembly = typeof(YooAssets).Assembly;
            object CreateModel(string modelName, string constantsName)
            {
                Type type = assembly.GetType("YooAsset." + modelName, throwOnError: true);
                Type constants = assembly.GetType("YooAsset." + constantsName, throwOnError: true);
                object model = Activator.CreateInstance(type, nonPublic: true);
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    if (field.FieldType == typeof(string)) field.SetValue(model, string.Empty);
                type.GetField("FileVersion").SetValue(model, constants.GetField("FileVersion").GetRawConstantValue());
                type.GetField("PackageName").SetValue(model, packageName);
                type.GetField("PackageVersion").SetValue(model, version);
                if (type.GetField("BuildPipeline") != null) type.GetField("BuildPipeline").SetValue(model, "Test");
                if (type.GetField("PackageNote") != null) type.GetField("PackageNote").SetValue(model, string.Empty);
                return model;
            }

            object manifest = CreateModel("BuildManifest", "PackageManifestConsts");
            manifest.GetType().GetMethod("BuildTagTable").Invoke(manifest, null);
            manifest.GetType().GetMethod("BuildDirectoryTable").Invoke(manifest, null);
            string manifestPath = Path.Combine(directory, YooAssetConfiguration.GetManifestBinaryFileName(packageName, version));
            assembly.GetType("YooAsset.PackageManifestHelper").GetMethod("SerializeManifestToBinary")
                .Invoke(null, new[] { manifestPath, manifest, null });
            File.WriteAllText(Path.Combine(directory, YooAssetConfiguration.GetPackageHashFileName(packageName, version)),
                HashUtility.ComputeFileCrc32(manifestPath));
            File.WriteAllText(Path.Combine(directory, YooAssetConfiguration.GetPackageVersionFileName(packageName)), version);

            object catalog = CreateModel("BuiltinCatalog", "BuiltinCatalogConsts");
            var catalogConstants = assembly.GetType("YooAsset.BuiltinCatalogConsts");
            string catalogPath = Path.Combine(directory, (string)catalogConstants.GetField("BinaryFileName").GetRawConstantValue());
            assembly.GetType("YooAsset.BuiltinCatalogHelper").GetMethod("SerializeToBinary")
                .Invoke(null, new[] { catalogPath, catalog });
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
