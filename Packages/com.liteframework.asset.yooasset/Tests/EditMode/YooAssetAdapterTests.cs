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
using UnityEngine.SceneManagement;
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
            => RunInPlayMode(CheckOfflineFallbackAsync);

        [UnityTest]
        public IEnumerator ReplacedPackageSurvivesDisposalOfFormerOwner()
            => RunInPlayMode(CheckReplacedPackageAsync);

        [UnityTest]
        public IEnumerator AdoptionPreservesExternalPackageAndItsLoadedManifest()
            => RunInPlayMode(CheckAdoptedPackageAsync);

        [UnityTest]
        public IEnumerator DisposeCancelsLoadingAndUnloadsTheCandidate()
            => RunInPlayMode(() => CheckSceneReleaseAsync(useReleaseAll: false));

        [UnityTest]
        public IEnumerator ReleaseAllCancelsLoadingAndUnloadsTheCandidate()
            => RunInPlayMode(() => CheckSceneReleaseAsync(useReleaseAll: true));

        [UnityTest]
        public IEnumerator DisposeWhileQuittingReleasesHandleWithoutUnloadingScene()
            => RunInPlayMode(() => CheckSceneReleaseOnShutdownAsync(destroyYooAssetsFirst: false));

        [UnityTest]
        public IEnumerator DisposeAfterYooAssetsDestroySkipsUnloadWithoutThrowing()
            => RunInPlayMode(() => CheckSceneReleaseOnShutdownAsync(destroyYooAssetsFirst: true));

        private static IEnumerator RunInPlayMode(Func<Task> scenario)
        {
            yield return new EnterPlayMode();
            Task test = scenario();
            while (!test.IsCompleted) yield return null;
            Exception failure = null;
            try { test.GetAwaiter().GetResult(); }
            catch (Exception error) { failure = error; }
            yield return new ExitPlayMode();
            if (failure != null) throw failure;
        }

        private static async Task CheckReplacedPackageAsync()
        {
            using var fixture = new SimulatedPackage();
            await using var host = fixture.CreateHost();
            await host.InitializeAndUpdateManifestAsync(fixture.Options);
            Assert.That(host.OwnsPackage, Is.True);
            YooAssets.Destroy();
            await Task.Yield();
            YooAssets.Initialize();
            ResourcePackage replacement = YooAssets.CreatePackage(fixture.Options.PackageName);
            await host.DisposeAsync();
            Assert.That(YooAssets.TryGetPackage(fixture.Options.PackageName, out var registered), Is.True);
            Assert.That(registered, Is.SameAs(replacement));
        }

        private static async Task CheckAdoptedPackageAsync()
        {
            using var fixture = new SimulatedPackage();
            YooAssets.Initialize();
            ResourcePackage external = YooAssets.CreatePackage(fixture.Options.PackageName);
            await using (var rejectingHost = fixture.CreateHost())
            {
                try
                {
                    await rejectingHost.InitializeAsync(fixture.Options);
                    Assert.Fail("默认配置应拒绝外部同名包。");
                }
                catch (InvalidOperationException) { }
            }

            fixture.Options.AdoptExistingPackage = true;
            await using (var host = fixture.CreateHost())
            {
                Assert.That(await host.InitializeAndUpdateManifestAsync(fixture.Options), Is.EqualTo(SimulatedPackage.Version));
                Assert.That(host.OwnsPackage, Is.False);
                Assert.That(host.Package, Is.SameAs(external));
            }

            await using (var host = new YooAssetPackageHost((_, _) => throw new AssertionException("不应重新初始化外部包。")))
            {
                Assert.That(await host.InitializeAndUpdateManifestAsync(fixture.Options), Is.EqualTo(SimulatedPackage.Version));
                Assert.That(host.Package, Is.SameAs(external));
            }

            Assert.That(YooAssets.TryGetPackage(fixture.Options.PackageName, out var retained), Is.True);
            Assert.That(retained, Is.SameAs(external));
            Assert.That(external.PackageValid, Is.True);
        }

        private static async Task CheckSceneReleaseAsync(bool useReleaseAll)
        {
            const string path = "Assets/Scenes/SampleScene.unity";
            using var fixture = new SimulatedPackage(path);
            await using var host = fixture.CreateHost();
            LogAssert.Expect(LogType.Log, $"Package '{fixture.Options.PackageName}' created file system: 'YooAsset.EditorFileSystem'.");
            await host.InitializeAndUpdateManifestAsync(fixture.Options);
            await using var service = new YooAssetSceneService(host);
            int sceneCount = SceneManager.sceneCount;
            AudioListener[] listeners = UnityEngine.Object.FindObjectsOfType<AudioListener>();
            foreach (AudioListener listener in listeners) listener.enabled = false;
            var progress = new CloseOnLoadStarted(() =>
            {
                if (useReleaseAll) service.ReleaseAll();
                else service.Dispose();
            });
            Task load = service.LoadAdditiveAsync(new AssetKey(path), progress);
            await progress.Started.Task;
            await service.DisposeAsync();
            Assert.That(load.IsCanceled, Is.True,
                load.Exception?.ToString() ?? $"场景操作状态：完成={load.IsCompleted}，取消={load.IsCanceled}，成功={load.IsCompletedSuccessfully}。");
            Assert.That(SceneManager.sceneCount, Is.EqualTo(sceneCount));
            var diagnostic = typeof(ResourcePackage).GetMethod("GetDiagnosticData", BindingFlags.Instance | BindingFlags.NonPublic);
            object data = diagnostic.Invoke(host.Package, null);
            var providers = (IEnumerable) data.GetType().GetField("ProviderInfos").GetValue(data);
            foreach (object provider in providers)
                Assert.That((int)provider.GetType().GetField("ReferenceCount").GetValue(provider), Is.Zero);
            load = null;
            await service.DisposeAsync();
            await host.DisposeAsync();
            LogAssert.Expect(LogType.Warning, "Async operation 'DownloadSchedulerOperation' has been aborted.");
            fixture.Dispose();
            foreach (AudioListener listener in listeners)
                if (listener != null) listener.enabled = true;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Yield();
            LogAssert.NoUnexpectedReceived();
        }

        private static async Task CheckSceneReleaseOnShutdownAsync(bool destroyYooAssetsFirst)
        {
            const string path = "Assets/Scenes/SampleScene.unity";
            using var fixture = new SimulatedPackage(path);
            await using var host = fixture.CreateHost();
            LogAssert.Expect(LogType.Log, $"Package '{fixture.Options.PackageName}' created file system: 'YooAsset.EditorFileSystem'.");
            await host.InitializeAndUpdateManifestAsync(fixture.Options);
            await using var service = new YooAssetSceneService(host);

            AudioListener[] listeners = UnityEngine.Object.FindObjectsOfType<AudioListener>();
            foreach (AudioListener listener in listeners) listener.enabled = false;
            try
            {
                await service.LoadAdditiveAsync(new AssetKey(path));
                UnityEngine.SceneManagement.Scene loaded = SceneManager.GetSceneByPath(path);
                Assert.That(loaded.isLoaded, Is.True);
                int sceneCount = SceneManager.sceneCount;

                if (destroyYooAssetsFirst)
                {
                    YooAssets.Destroy();
                    LogAssert.Expect(LogType.Warning, "Async operation 'DownloadSchedulerOperation' has been aborted.");
                }
                else
                {
                    host.MarkApplicationQuitting();
                }

                await service.DisposeAsync();
                service.ReleaseAll();
                Assert.That(SceneManager.sceneCount, Is.EqualTo(sceneCount));

                if (!destroyYooAssetsFirst)
                {
                    var diagnostic = typeof(ResourcePackage).GetMethod("GetDiagnosticData", BindingFlags.Instance | BindingFlags.NonPublic);
                    object data = diagnostic.Invoke(host.Package, null);
                    var providers = (IEnumerable)data.GetType().GetField("ProviderInfos").GetValue(data);
                    foreach (object provider in providers)
                        Assert.That((int)provider.GetType().GetField("ReferenceCount").GetValue(provider), Is.Zero);
                }

                if (loaded.isLoaded)
                {
                    AsyncOperation unload = SceneManager.UnloadSceneAsync(loaded);
                    while (unload != null && !unload.isDone) await Task.Yield();
                }

                await host.DisposeAsync();
                if (!destroyYooAssetsFirst)
                    LogAssert.Expect(LogType.Warning, "Async operation 'DownloadSchedulerOperation' has been aborted.");
                fixture.Dispose();
            }
            finally
            {
                foreach (AudioListener listener in listeners)
                    if (listener != null) listener.enabled = true;
            }

            LogAssert.NoUnexpectedReceived();
        }

        private sealed class CloseOnLoadStarted : IProgress<float>
        {
            private readonly Action _close;
            public readonly TaskCompletionSource<bool> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public CloseOnLoadStarted(Action close) => _close = close;

            public void Report(float value)
            {
                if (value != 0f) return;
                _close();
                Started.SetResult(true);
            }
        }

        private sealed class SimulatedPackage : IDisposable
        {
            public const string Version = "1.0.0";
            private readonly string _root = Path.GetFullPath(Path.Combine("Artifacts", "LiteFrameworkTests", Guid.NewGuid().ToString("N")));
            public readonly YooAssetPackageOptions Options = new() { PackageName = "Backport-" + Guid.NewGuid().ToString("N") };
            private bool _disposed;

            public SimulatedPackage(string scenePath = null)
            {
                Directory.CreateDirectory(_root);
                LogAssert.Expect(LogType.Log, "YooAssetSettings not found, using default configuration.");
                WriteBuiltinPackage(_root, Options.PackageName, Version, scenePath);
            }

            public YooAssetPackageHost CreateHost() => new((_, _) => new EditorSimulateModeOptions
            {
                EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(_root)
            });

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                YooAssets.Destroy();
                Directory.Delete(_root, true);
            }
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

        private static void WriteBuiltinPackage(string directory, string packageName, string version, string scenePath = null)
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
            if (scenePath != null)
            {
                Type manifestType = manifest.GetType();
                manifestType.GetField("BuildBundleType").SetValue(manifest, (int)EBundleType.VirtualAssetBundle);
                Type assetType = assembly.GetType("YooAsset.BuildAsset", throwOnError: true);
                object asset = Activator.CreateInstance(assetType);
                assetType.GetField("Address").SetValue(asset, scenePath);
                assetType.GetField("AssetPath").SetValue(asset, scenePath);
                assetType.GetField("AssetGuid").SetValue(asset, string.Empty);
                assetType.GetField("DependentBundleIDs").SetValue(asset, Array.Empty<int>());
                ((IList)manifestType.GetField("AssetList").GetValue(manifest)).Add(asset);

                Type bundleType = assembly.GetType("YooAsset.BuildBundle", throwOnError: true);
                object bundle = Activator.CreateInstance(bundleType);
                bundleType.GetField("BundleName").SetValue(bundle, "test-scene.bundle");
                bundleType.GetField("FileHash").SetValue(bundle, "00000000000000000000000000000000");
                bundleType.GetField("DependentBundleIDs").SetValue(bundle, Array.Empty<int>());
                ((IList)manifestType.GetField("BundleList").GetValue(manifest)).Add(bundle);
            }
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
