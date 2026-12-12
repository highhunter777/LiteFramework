using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Entity.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace LiteFramework.Entity.Unity.PlayModeTests
{
    /// <summary>验证 Unity 实例生命周期、资源租约和实体复用集成。</summary>
    public sealed class PoolPlayModeTests
    {
        private readonly List<GameObject> _objects = new();

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (GameObject gameObject in _objects)
                if (gameObject != null) Object.Destroy(gameObject);
            _objects.Clear();
            yield return null;
        }

        [UnityTest]
        public IEnumerator GameObjectPoolWarmsReusesAndRejectsForeignOrDestroyedInstances()
        {
            GameObject prefab = Create("Prefab");
            prefab.AddComponent<PoolProbe>();
            GameObject parent = Create("Parent");
            using var pool = new GameObjectPool(parent.transform);
            pool.Prewarm(prefab, 2);
            Transform root = parent.transform.GetChild(0);
            Assert.That(root.gameObject.activeSelf, Is.False);
            Assert.That(root.childCount, Is.EqualTo(2));
            GameObject warm = root.GetChild(1).gameObject;

            var position = new Vector3(3, 2, 1);
            GameObject first = pool.Spawn(prefab, position, Quaternion.identity, parent.transform);
            Assert.That(first, Is.SameAs(warm));
            PoolProbe probe = first.GetComponent<PoolProbe>();
            Assert.That(probe.PositionOnEnable, Is.EqualTo(position));
            Assert.That(probe.ParentOnEnable, Is.SameAs(parent.transform));
            Assert.That(probe.Spawns, Is.EqualTo(1));
            Assert.That(pool.Release(prefab), Is.False);
            Assert.That(pool.Release(first), Is.True);
            Assert.That(probe.Despawns, Is.EqualTo(1));
            Assert.That(probe.ActiveOnDespawn, Is.True);
            Assert.That(first.activeSelf, Is.False);
            Assert.That(pool.Release(first), Is.False);

            Object.Destroy(first);
            yield return null;
            GameObject replacement = pool.Spawn(prefab);
            Assert.That(replacement == null, Is.False);
            Assert.That(replacement, Is.Not.SameAs(first));
            Object.Destroy(replacement);
            yield return null;
            Assert.That(pool.Release(replacement), Is.False);

            GameObject overflow = pool.Spawn(prefab);
            Assert.That(pool.Release(overflow, maxIdle: 0), Is.True);
            yield return null;
            Assert.That(overflow == null, Is.True);
        }

        [UnityTest]
        public IEnumerator ComponentPoolWarmsAndReusesTheSameComponent()
        {
            PoolProbe prefab = Create("Component").AddComponent<PoolProbe>();
            GameObject parent = Create("PoolParent");
            using var pool = new ComponentPool<PoolProbe>(prefab, maxIdle: 1, parent: parent.transform);
            pool.Prewarm(3);
            Transform root = parent.transform.GetChild(0);
            Assert.That(root.childCount, Is.EqualTo(1));
            PoolProbe warm = root.GetChild(0).GetComponent<PoolProbe>();
            PoolProbe first = pool.Spawn();
            Assert.That(first, Is.SameAs(warm));
            Assert.That(first.Spawns, Is.EqualTo(1));
            Assert.That(pool.Release(prefab), Is.False);
            Assert.That(pool.Release(first), Is.True);
            Assert.That(pool.Release(first), Is.False);
            Assert.That(first.Despawns, Is.EqualTo(1));
            Assert.That(pool.Spawn(), Is.SameAs(first));

            Object.Destroy(first.gameObject);
            yield return null;
            Assert.That(pool.Release(first), Is.False);
            Assert.That(pool.Spawn() == null, Is.False);
        }

        [UnityTest]
        public IEnumerator AssetPoolOwnsOneLeaseAndReturnsLateLoadsAfterClear()
        {
            var assets = new Assets(Create("Asset"));
            using var pool = new AssetPrefabPool(assets);
            pool.PrewarmAsync(new AssetKey("asset"), 1).GetAwaiter().GetResult();
            GameObject first = pool.SpawnAsync(new AssetKey("asset")).GetAwaiter().GetResult();
            Assert.That(assets.Loads, Is.EqualTo(1));
            Assert.That(pool.Release(new AssetKey("other"), first), Is.False);
            Assert.That(pool.Release(new AssetKey("asset"), first), Is.True);
            Assert.That(pool.SpawnAsync(new AssetKey("asset")).GetAwaiter().GetResult(), Is.SameAs(first));
            pool.Clear();
            Assert.That(assets.Releases, Is.EqualTo(1));

            assets.WaitForLoad = new TaskCompletionSource<bool>();
            Task<GameObject> pending = pool.SpawnAsync(new AssetKey("asset")).AsTask();
            pool.Clear();
            assets.WaitForLoad.SetResult(true);
            yield return new WaitUntil(() => pending.IsCompleted);
            Assert.That(pending.IsCanceled, Is.True);
            Assert.That(assets.Releases, Is.EqualTo(2));

            assets.WaitForLoad = null;
            pool.SpawnAsync(new AssetKey("asset")).GetAwaiter().GetResult();
            pool.Dispose();
            pool.Dispose();
            Assert.That(assets.Releases, Is.EqualTo(3));
            yield return null;
            Assert.That(first == null, Is.True);
        }

        [UnityTest]
        public IEnumerator EntityServiceBindsReusesAndReturnsUnityViews()
        {
            GameObject prefab = Create("View");
            prefab.AddComponent<UnityEntityView>();
            var assets = new Assets(prefab);
            using var factory = new UnityEntityViewFactory(assets);
            using var service = new EntityService(factory);
            var descriptor = new EntityDescriptor(new AssetKey("view"), "actors");
            EntityHandle first = service.SpawnAsync(descriptor).GetAwaiter().GetResult();
            Assert.That(service.TryGetView(first, out UnityEntityView view), Is.True);
            Assert.That(view.Handle, Is.EqualTo(first));
            Assert.That(view.gameObject.activeSelf, Is.True);
            Assert.That(service.Despawn(first), Is.True);
            Assert.That(view.Handle.IsValid, Is.False);
            Assert.That(view.gameObject.activeSelf, Is.False);

            EntityHandle next = service.SpawnAsync(descriptor).GetAwaiter().GetResult();
            Assert.That(service.TryGetView(next, out UnityEntityView nextView), Is.True);
            Assert.That(nextView, Is.SameAs(view));
            Assert.That(service.Despawn(first), Is.False);
            Assert.That(view.Handle, Is.EqualTo(next));
            Assert.That(assets.Loads, Is.EqualTo(1));
            Assert.That(service.DespawnGroup("actors"), Is.EqualTo(1));
            service.Dispose();
            Assert.That(assets.Releases, Is.EqualTo(1));
            yield return null;
            Assert.That(view == null, Is.True);
        }

        private GameObject Create(string name)
        {
            var gameObject = new GameObject(name);
            _objects.Add(gameObject);
            return gameObject;
        }

        private sealed class Assets : IAssetService
        {
            private readonly GameObject _prefab;
            public TaskCompletionSource<bool> WaitForLoad;
            public int Loads;
            public int Releases;

            public Assets(GameObject prefab) => _prefab = prefab;

            public async ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
            {
                Loads++;
                if (WaitForLoad != null) await WaitForLoad.Task;
                return new AssetLease<T>((T)(object)_prefab, () => Releases++);
            }

            public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key,
                CancellationToken ct = default) where T : class => (true, await LoadAsync<T>(key, ct));

            public void ReleaseAll() => throw new NotSupportedException();
        }
    }
}
