using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using Luban;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace LiteFramework.Config.Luban.Tests
{
    /// <summary>验证配置字节独立于文本资源租约，并可由 Luban 读取。</summary>
    public sealed class AssetLubanByteLoaderTests
    {
        [UnityTest]
        public IEnumerator ReleasesLeaseBeforeReturningBytes()
        {
            var assets = new TestAssets();
            var loader = new AssetLubanByteLoader(assets, "Data/{0}.bytes");
            using var container = new LubanConfigContainer<int>(loader,
                new LubanConfigOptions { TableNames = new[] { "items" } }, read =>
                {
                    Assert.That(assets.Lease.IsDisposed, Is.True);
                    return read("items").ReadInt();
                });

            var task = container.LoadAsync().AsTask();
            while (!task.IsCompleted) yield return null;
            Assert.That(task.GetAwaiter().GetResult(), Is.EqualTo(42));
            Assert.That(assets.LastAssetKey, Is.EqualTo(new AssetKey("Data/items.bytes")));
            Assert.That(assets.Releases, Is.EqualTo(1));
        }

        private sealed class TestAssets : IAssetService
        {
            public AssetLease<TextAsset> Lease { get; private set; }
            public AssetKey LastAssetKey { get; private set; }
            public int Releases { get; private set; }

            public async ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
            {
                await Task.Yield();
                LastAssetKey = key;
                // Luban 用一个字节编码整数 42，该字节也是星号的文本编码。
                var asset = new TextAsset("*");
                Lease = new AssetLease<TextAsset>(asset, () =>
                {
                    Releases++;
                    UnityEngine.Object.Destroy(asset);
                });
                return (AssetLease<T>)(object)Lease;
            }

            public ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default)
                where T : class => throw new NotSupportedException();

            public void ReleaseAll() => throw new NotSupportedException();
        }
    }
}
