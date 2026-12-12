using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Vfx.Unity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace LiteFramework.Vfx.Unity.PlayModeTests
{
    /// <summary>验证特效跟随、定时回收、句柄代次与批量停止。</summary>
    public sealed class VfxPlayModeTests
    {
        private GameObject _prefab;
        private GameObject _anchor;
        private UnityVfxService _service;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _prefab = new GameObject("VfxPrefab");
            _prefab.AddComponent<ParticleSystem>();
            _anchor = new GameObject("VfxAnchor");
            _service = new UnityVfxService(new Assets(_prefab));
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _service?.Dispose();
            if (_prefab != null) Object.Destroy(_prefab);
            if (_anchor != null) Object.Destroy(_anchor);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FollowTimeoutReuseAndStaleHandleAreSafe()
        {
            var request = new VfxPlayRequest(new AssetKey("vfx"), Vector3.zero, Quaternion.identity, _anchor.transform, durationOverride: 0.15f);
            Task<VfxHandle> loading = _service.PlayAsync(request).AsTask();
            yield return new WaitUntil(() => loading.IsCompleted);
            VfxHandle oldHandle = loading.GetAwaiter().GetResult();
            VfxAutoRecycleAgent firstAgent = Object.FindObjectOfType<VfxAutoRecycleAgent>(true);
            _anchor.transform.position = new Vector3(3, 2, 1);
            yield return null;
            Assert.That(_service.IsAlive(oldHandle), Is.True);
            yield return new WaitUntil(() => !_service.IsAlive(oldHandle));
            Assert.That(_service.ActiveCount, Is.Zero);

            Task<VfxHandle> nextLoad = _service.PlayAsync(new VfxPlayRequest(new AssetKey("vfx"), Vector3.zero, Quaternion.identity, durationOverride: 1f)).AsTask();
            yield return new WaitUntil(() => nextLoad.IsCompleted);
            VfxHandle next = nextLoad.GetAwaiter().GetResult();
            VfxAutoRecycleAgent nextAgent = Object.FindObjectOfType<VfxAutoRecycleAgent>(true);
            Assert.That(nextAgent, Is.SameAs(firstAgent));
            Assert.That(next.Generation, Is.Not.EqualTo(oldHandle.Generation));
            Assert.That(_service.Stop(oldHandle, true), Is.False);
            Assert.That(_service.IsAlive(next), Is.True);
            Assert.That(_service.Stop(next, true), Is.True);
        }

        [UnityTest]
        public IEnumerator StopAllClearsActiveInstances()
        {
            Task<VfxHandle> first = _service.PlayAsync(new VfxPlayRequest(new AssetKey("vfx"), Vector3.zero, Quaternion.identity, durationOverride: 1f)).AsTask();
            Task<VfxHandle> second = _service.PlayAsync(new VfxPlayRequest(new AssetKey("vfx"), Vector3.one, Quaternion.identity, durationOverride: 1f)).AsTask();
            yield return new WaitUntil(() => first.IsCompleted && second.IsCompleted);
            _service.StopAll(true);
            Assert.That(_service.ActiveCount, Is.Zero);
            Assert.That(_service.IsAlive(first.Result), Is.False);
            Assert.That(_service.IsAlive(second.Result), Is.False);
        }

        private sealed class Assets : IAssetService
        {
            private readonly GameObject _asset;
            public Assets(GameObject asset) => _asset = asset;
            public ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class =>
                new ValueTask<AssetLease<T>>(new AssetLease<T>((T)(object)_asset));
            public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class => (true, await LoadAsync<T>(key, ct));
            public void ReleaseAll() { }
        }
    }
}
