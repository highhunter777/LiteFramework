using System;
using System.IO;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Logging;
using LiteFramework.Unity.Asset;
using LiteFramework.Unity.Logging;
using LiteFramework.Unity.Pool;
using LiteFramework.Unity.Scene;
using LiteFramework.Unity.Vfs;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace LiteFramework.Unity.Tests
{
    /// <summary>
    /// 验证框架服务与 Unity API 的适配行为。
    /// </summary>
    public sealed class UnityAdapterTests
    {
        [Test]
        public void UnityPathProviderUsesPersistentDataRootAndSafeSubdirectory()
        {
            var provider = new UnityPathProvider("profile/data");
            string expectedRoot = Path.GetFullPath(Path.Combine(UnityEngine.Application.persistentDataPath, "profile", "data"));
            Assert.That(provider.RootPath, Is.EqualTo(expectedRoot));
            Assert.Throws<ArgumentException>(() => new UnityPathProvider("../outside"));
        }

        [Test]
        public void AssetAndSceneServicesRejectEmptyKeys()
        {
            using var assets = new ResourcesAssetService();
            using var scenes = new UnitySceneService();
            Assert.Throws<ArgumentException>(() => assets.LoadAsync<GameObject>(AssetKey.Empty).GetAwaiter().GetResult());
            Assert.Throws<ArgumentException>(() => assets.TryLoadAsync<GameObject>(AssetKey.Empty).GetAwaiter().GetResult());
            Assert.Throws<ArgumentException>(() => scenes.LoadSingleAsync(AssetKey.Empty).GetAwaiter().GetResult());
            Assert.Throws<ArgumentException>(() => scenes.LoadAdditiveAsync(AssetKey.Empty).GetAwaiter().GetResult());
            Assert.Throws<ArgumentException>(() => scenes.UnloadAdditiveAsync(AssetKey.Empty).GetAwaiter().GetResult());
        }

        [Test]
        public void ClosedServicesRejectFurtherRequests()
        {
            var assets = new ResourcesAssetService();
            assets.ReleaseAll();
            Assert.Throws<ObjectDisposedException>(() => assets.LoadAsync<UnityEngine.GameObject>(new AssetKey("missing")).AsTask().GetAwaiter().GetResult());

            var scenes = new UnitySceneService();
            scenes.ReleaseAll();
            Assert.Throws<ObjectDisposedException>(() => scenes.LoadSingleAsync(new AssetKey("missing")).GetAwaiter().GetResult());
            scenes.ReleaseAll();
        }

        [Test]
        public void PoolPositionsBeforeRentAndSkipsExternallyDestroyedInstances()
        {
            var prefab = new GameObject("Pool prefab");
            var parent = new GameObject("Pool parent");
            int rentCalls = 0;
            int returnCalls = 0;
            var position = new Vector3(1, 2, 3);
            var rotation = Quaternion.Euler(0, 30, 0);
            var lease = new AssetLease<GameObject>(prefab);
            try
            {
                using var pool = new GameObjectPool(lease, maxSize: 1, onRent: instance =>
                {
                    rentCalls++;
                    Assert.That(instance.activeSelf, Is.False);
                    Assert.That(instance.transform.position, Is.EqualTo(position));
                    Assert.That(Quaternion.Angle(instance.transform.rotation, rotation), Is.LessThan(0.01f));
                    Assert.That(instance.transform.parent, Is.SameAs(parent.transform));
                }, onReturn: instance =>
                {
                    returnCalls++;
                    Assert.That(instance.activeSelf, Is.False);
                });
                pool.Prewarm(3);
                Assert.That(pool.AvailableCount, Is.EqualTo(1));
                var first = pool.Rent(position, rotation, parent.transform);
                var second = pool.Rent(position, rotation, parent.transform);
                pool.Return(first);
                pool.Return(second);
                Assert.That(second == null, Is.True);
                Assert.That(pool.AvailableCount, Is.EqualTo(1));
                Object.DestroyImmediate(first);
                var third = pool.Rent(position, rotation, parent.transform);
                Assert.That(third != null, Is.True);
                Assert.That(third, Is.Not.SameAs(first));
                Object.DestroyImmediate(third);
                pool.Return(third);
                Assert.That(pool.LeasedCount, Is.Zero);
                Assert.That(rentCalls, Is.EqualTo(3));
                Assert.That(returnCalls, Is.EqualTo(2));
                pool.Dispose();
                Assert.That(lease.IsDisposed, Is.True);
                Assert.Throws<ObjectDisposedException>(() => pool.Rent());
            }
            finally
            {
                Object.DestroyImmediate(parent);
                Object.DestroyImmediate(prefab);
            }
        }

        [Test]
        public void UnitySinkForwardsExceptionAsAnExceptionLog()
        {
            var logger = new LoggerFactory(new ILogSink[] { new UnityLogSink() }).CreateLogger("adapter");
            LogAssert.Expect(LogType.Warning, "[adapter] warning");
            LogAssert.Expect(LogType.Exception, "InvalidOperationException: sample failure");
            logger.Write(LogLevel.Warning, "warning", new InvalidOperationException("sample failure"));
        }
    }
}
