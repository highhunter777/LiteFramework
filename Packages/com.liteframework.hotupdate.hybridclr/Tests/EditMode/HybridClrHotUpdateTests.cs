using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Errors;
using LiteFramework.HotUpdate.HybridClr.Editor;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using DiskFile = System.IO.File;

namespace LiteFramework.HotUpdate.HybridClr.Tests
{
    /// <summary>验证热更清单、校验、排序、资源租约和入口解析。</summary>
    public sealed class HybridClrHotUpdateTests
    {
        [Test]
        public void ManifestRoundTripsAndHashMatchesKnownVector()
        {
            const string sha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            var manifest = new HotUpdateManifest { HotUpdateAssemblies = new[] { File("Game.dll.bytes", "abc") } };
            var parsed = HotUpdateManifest.Parse(JsonUtility.ToJson(manifest));
            Assert.That(parsed.AotMetadataAssemblies, Is.Empty);
            Assert.That(parsed.HotUpdateAssemblies.Single().FileName, Is.EqualTo("Game.dll.bytes"));
            Assert.That(parsed.HotUpdateAssemblies.Single().Sha256, Is.EqualTo(sha256));
            parsed.HotUpdateAssemblies[0].Sha256 = sha256.ToUpperInvariant();
            HotUpdateManifest.VerifySha256(parsed.HotUpdateAssemblies[0], Encoding.UTF8.GetBytes("abc"));
        }

        [TestCase("")]
        [TestCase("not-json")]
        [TestCase("{}")]
        [TestCase("{\"AotMetadataAssemblies\":[],\"HotUpdateAssemblies\":[{\"FileName\":\"../Outside.dll.bytes\"}]}")]
        [TestCase("{\"AotMetadataAssemblies\":[],\"HotUpdateAssemblies\":[{\"FileName\":\"X.dll.bytes\",\"Sha256\":\"bad\"}]}")]
        [TestCase("{\"AotMetadataAssemblies\":[],\"HotUpdateAssemblies\":[{\"FileName\":\"X.dll.bytes\"},{\"FileName\":\"x.dll.bytes\"}]}")]
        public void ManifestRejectsInvalidEntries(string json) =>
            Assert.Throws<InvalidDataException>(() => HotUpdateManifest.Parse(json));

        [Test]
        public void DnlibSortsRealAssembliesBeforeTheirConsumers()
        {
            var files = new[] { typeof(HybridClrHotUpdateTests).Assembly.Location, typeof(HotUpdateManifest).Assembly.Location,
                typeof(HotUpdateBuildTools).Assembly.Location };
            var ordered = HotUpdateBuildTools.SortByDependencies(files);
            CollectionAssert.AreEqual(new[] { files[1], files[2], files[0] }, ordered);
        }

        [Test]
        public void TopologyRejectsCyclesAndIgnoresExternalDependencies()
        {
            var graph = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["A"] = new[] { "b", "External" },
                ["B"] = new[] { "C" },
                ["C"] = Array.Empty<string>()
            };

            CollectionAssert.AreEqual(new[] { "C", "B", "A" }, HotUpdateBuildTools.SortGraph(graph));
            graph["C"] = new[] { "A" };
            Assert.Throws<InvalidDataException>(() => HotUpdateBuildTools.SortGraph(graph));
        }

        [Test]
        public void LoadsMetadataBeforeAssembliesThroughAssetLeasesAndCreatesEntry()
        {
            using var assets = CreateAssets();
            var calls = new List<string>();
            var service = new HybridClrHotUpdateService(assets, new HotUpdateOptions { EntryTypeName = typeof(Entry).FullName },
                bytes =>
                {
                    calls.Add(Encoding.UTF8.GetString(bytes));
                    return typeof(Entry).Assembly;
                },
                bytes => calls.Add(Encoding.UTF8.GetString(bytes)));

            Assert.Throws<InvalidOperationException>(() => service.CreateEntry<Entry>());
            service.LoadAsync().GetAwaiter().GetResult();
            service.LoadAsync().GetAwaiter().GetResult();

            CollectionAssert.AreEqual(new[] { "metadata", "dependency", "entry" }, calls);
            CollectionAssert.AreEqual(new[] { HotUpdateManifest.DefaultFileName, "AOT/Native.dll.bytes", "HotUpdate/Dependency.dll.bytes",
                "HotUpdate/Entry.dll.bytes" }, assets.Requests);
            Assert.That(assets.Released, Is.EqualTo(4));
            Assert.That(service.IsLoaded, Is.True);
            Assert.That(service.ActiveSource, Is.EqualTo("assets"));
            Assert.That(service.LoadedAssemblies.Count, Is.EqualTo(2));
            Assert.That(service.CreateEntry<Entry>(), Is.Not.Null);
            Assert.That(service.CreateEntry<IHotUpdateEntry>(typeof(Entry).AssemblyQualifiedName), Is.TypeOf<Entry>());
            Assert.Throws<InvalidOperationException>(() => service.CreateEntry<Entry>(typeof(HybridClrHotUpdateTests).FullName));
        }

        [Test]
        public void HashFailurePreventsAllRuntimeLoadsAndCanBeRetried()
        {
            using var assets = CreateAssets("bad data");
            int loaded = 0;
            var service = new HybridClrHotUpdateService(assets, new HotUpdateOptions(),
                _ => { loaded++; return typeof(Entry).Assembly; }, _ => loaded++);

            Assert.Throws<InvalidDataException>(() => service.LoadAsync().GetAwaiter().GetResult());
            Assert.That(loaded, Is.Zero);
            Assert.That(assets.Released, Is.EqualTo(4));
            Assert.That(service.IsLoaded, Is.False);
            assets.Put("HotUpdate/Entry.dll.bytes", "entry");
            service.LoadAsync().GetAwaiter().GetResult();
            Assert.That(loaded, Is.EqualTo(3));
        }

        [Test]
        public void DisabledHashValidationAllowsDifferentBytesAndRetriesApplyFromFailure()
        {
            using var assets = CreateAssets("modified");
            int attempts = 0;
            var calls = new List<string>();
            var options = new HotUpdateOptions { VerifySha256 = false };
            var service = new HybridClrHotUpdateService(assets, options, bytes =>
            {
                string value = Encoding.UTF8.GetString(bytes);
                calls.Add(value);
                if (value == "modified" && attempts++ == 0) throw new BadImageFormatException();
                return typeof(Entry).Assembly;
            }, bytes => calls.Add(Encoding.UTF8.GetString(bytes)));

            Assert.Throws<InvalidDataException>(() => service.LoadAsync().GetAwaiter().GetResult());
            Assert.That(service.IsLoaded, Is.False);
            service.LoadAsync().GetAwaiter().GetResult();
            CollectionAssert.AreEqual(new[] { "metadata", "dependency", "modified", "modified" }, calls);
            Assert.That(assets.Requests, Has.Count.EqualTo(4));
        }

        [Test]
        public void CancellationBeforeLoadLeavesServiceUnloaded()
        {
            using var assets = CreateAssets();
            var service = new HybridClrHotUpdateService(assets, new HotUpdateOptions(),
                _ => throw new AssertionException("不应加载程序集。"), _ => throw new AssertionException("不应加载元数据。"));
            Assert.Catch<OperationCanceledException>(() => service.LoadAsync(new CancellationToken(true)).GetAwaiter().GetResult());
            Assert.That(assets.Requests, Is.Empty);
            Assert.That(service.IsLoaded, Is.False);
        }

        [UnityTest]
        public IEnumerator AssetPreflightSkipsCorruptSlotAndLoadsTheNextSlot()
        {
            Task load = CheckDiskFallbackAsync();
            while (!load.IsCompleted) yield return null;
            load.GetAwaiter().GetResult();
        }

        private static async Task CheckDiskFallbackAsync()
        {
            string root = Path.GetFullPath(Path.Combine("Artifacts", "LiteFrameworkTests", Guid.NewGuid().ToString("N")));
            string corrupt = Path.Combine(root, "hot");
            string valid = Path.Combine(root, "hot.previous");
            string metadata = Path.Combine(root, "AOT");
            Directory.CreateDirectory(metadata);
            try
            {
                const string manifestName = "GameManifest.json";
                var manifest = new HotUpdateManifest
                {
                    AotMetadataAssemblies = new[] { File("Native.dll.bytes", "metadata") },
                    HotUpdateAssemblies = new[] { File("Game.dll.bytes", "recovered") }
                };
                DiskFile.WriteAllText(Path.Combine(metadata, "Native.dll.bytes"), "metadata");
                foreach (string slot in new[] { corrupt, valid })
                {
                    Directory.CreateDirectory(slot);
                    DiskFile.WriteAllText(Path.Combine(slot, manifestName), JsonUtility.ToJson(manifest));
                    DiskFile.WriteAllText(Path.Combine(slot, "Game.dll.bytes"), slot == corrupt ? "bad data" : "recovered");
                }

                using var assets = new FakeAssets();
                var calls = new List<string>();
                var options = new HotUpdateOptions
                {
                    ManifestKey = new AssetKey("Manifests/" + manifestName),
                    VerifySha256 = false,
                    FallbackDiskSlotDirectories = new[] { corrupt, valid },
                    FallbackAotMetadataDirectory = metadata
                };
                var service = new HybridClrHotUpdateService(assets, options, bytes =>
                {
                    calls.Add(Encoding.UTF8.GetString(bytes));
                    return typeof(Entry).Assembly;
                }, bytes => calls.Add(Encoding.UTF8.GetString(bytes)));

                await service.LoadAsync();

                Assert.That(service.ActiveSource, Is.EqualTo(valid));
                Assert.That(service.IsLoaded, Is.True);
                Assert.That(assets.Requests, Is.EqualTo(new[] { options.ManifestKey.Value }));
                Assert.That(calls, Is.EqualTo(new[] { "metadata", "recovered" }));
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void EditorUsesCompiledEntryWithoutReadingBinaryAssets()
        {
            using var assets = CreateAssets();
            var service = new HybridClrHotUpdateService(assets, new HotUpdateOptions { EntryTypeName = typeof(Entry).AssemblyQualifiedName });
            service.LoadAsync().GetAwaiter().GetResult();
            Assert.That(assets.Requests, Is.Empty);
            Assert.That(service.CreateEntry<IHotUpdateEntry>(), Is.TypeOf<Entry>());
        }

        private static FakeAssets CreateAssets(string entryBytes = "entry")
        {
            var manifest = new HotUpdateManifest
            {
                AotMetadataAssemblies = new[] { File("Native.dll.bytes", "metadata") },
                HotUpdateAssemblies = new[] { File("Dependency.dll.bytes", "dependency"), File("Entry.dll.bytes", "entry") }
            };
            var assets = new FakeAssets();
            assets.Put(HotUpdateManifest.DefaultFileName, JsonUtility.ToJson(manifest));
            assets.Put("AOT/Native.dll.bytes", "metadata");
            assets.Put("HotUpdate/Dependency.dll.bytes", "dependency");
            assets.Put("HotUpdate/Entry.dll.bytes", entryBytes);
            return assets;
        }

        private static HotUpdateManifest.AssemblyFile File(string name, string contents) => new()
        {
            FileName = name,
            Sha256 = HotUpdateManifest.ComputeSha256(Encoding.UTF8.GetBytes(contents))
        };

        /// <summary>提供可实例化的热更入口供契约测试使用。</summary>
        public sealed class Entry : IHotUpdateEntry
        {
            public Task StartAsync(IServiceProvider context, CancellationToken ct = default) => Task.CompletedTask;
        }

        /// <summary>提供内存资源并记录请求和归还顺序。</summary>
        private sealed class FakeAssets : IAssetService, IDisposable
        {
            private readonly Dictionary<string, TextAsset> _assets = new();
            public readonly List<string> Requests = new();
            public int Released { get; private set; }

            public void Put(string key, string content)
            {
                if (_assets.TryGetValue(key, out var previous)) UnityEngine.Object.DestroyImmediate(previous);
                _assets[key] = new TextAsset(content);
            }

            public ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
            {
                ct.ThrowIfCancellationRequested();
                Requests.Add(key.Value);
                if (!_assets.TryGetValue(key.Value, out var asset))
                    throw new LiteException(AssetErrorCodes.NotFound, $"缺少测试资源：{key}。");
                return new ValueTask<AssetLease<T>>(new AssetLease<T>((T)(object)asset, () => Released++));
            }

            public ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default)
                where T : class => throw new NotSupportedException();

            public void ReleaseAll() => Dispose();

            public void Dispose()
            {
                foreach (TextAsset asset in _assets.Values) UnityEngine.Object.DestroyImmediate(asset);
                _assets.Clear();
            }
        }
    }
}
