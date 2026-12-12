using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Clock;
using LiteFramework.Vfx.Unity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace LiteFramework.Vfx.Unity.PlayModeTests
{
    /// <summary>验证特效跟随、回收、预算、归属和世界时钟。</summary>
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

        [UnityTest]
        public IEnumerator RejectBudgetKeepsFirstEffectWhenRequestsOverlap()
        {
            Configure(new VfxServiceOptions { MaxActive = 1, OverflowPolicy = VfxOverflowPolicy.Reject });
            var request = CreateRequest();
            Task<VfxHandle> first = _service.PlayAsync(request).AsTask();
            Task<VfxHandle> second = _service.PlayAsync(request).AsTask();
            yield return new WaitUntil(() => first.IsCompleted && second.IsCompleted);

            Assert.That(_service.ActiveCount, Is.EqualTo(1));
            Assert.That(_service.RejectedCount, Is.EqualTo(1));
            Assert.That(_service.AutoRecycledCount, Is.Zero);
            VfxHandle a = first.GetAwaiter().GetResult();
            VfxHandle b = second.GetAwaiter().GetResult();
            Assert.That(a.Equals(default) ^ b.Equals(default), Is.True);
            Assert.That(_service.IsAlive(a.Equals(default) ? b : a), Is.True);
        }

        [UnityTest]
        public IEnumerator RecycleBudgetEvictsTheOldestActiveEffect()
        {
            Configure(new VfxServiceOptions { MaxActive = 2 });
            var owner = new object();
            Task<VfxHandle> first = _service.PlayAsync(CreateRequest(owner)).AsTask();
            yield return new WaitUntil(() => first.IsCompleted);
            Task<VfxHandle> second = _service.PlayAsync(CreateRequest()).AsTask();
            yield return new WaitUntil(() => second.IsCompleted);
            Task<VfxHandle> third = _service.PlayAsync(CreateRequest()).AsTask();
            yield return new WaitUntil(() => third.IsCompleted);

            _service.StopAll(owner, immediate: true);
            Assert.That(_service.IsAlive(first.GetAwaiter().GetResult()), Is.False);
            Assert.That(_service.IsAlive(second.GetAwaiter().GetResult()), Is.True);
            Assert.That(_service.IsAlive(third.GetAwaiter().GetResult()), Is.True);
            Assert.That(_service.ActiveCount, Is.EqualTo(2));
            Assert.That(_service.AutoRecycledCount, Is.EqualTo(1));
            Assert.That(_service.RejectedCount, Is.Zero);
        }

        [UnityTest]
        public IEnumerator StopAllByOwnerLeavesOtherEffectsPlaying()
        {
            var owner = new object();
            var otherOwner = new object();
            Task<VfxHandle> first = _service.PlayAsync(CreateRequest(owner)).AsTask();
            Task<VfxHandle> second = _service.PlayAsync(CreateRequest(owner)).AsTask();
            Task<VfxHandle> other = _service.PlayAsync(CreateRequest(otherOwner)).AsTask();
            Task<VfxHandle> unowned = _service.PlayAsync(CreateRequest()).AsTask();
            yield return new WaitUntil(() => first.IsCompleted && second.IsCompleted && other.IsCompleted && unowned.IsCompleted);
            Assert.That(_service.ActiveCount, Is.EqualTo(4));

            _service.StopAll(owner, immediate: true);
            _service.StopAll(owner, immediate: true);

            Assert.That(_service.IsAlive(first.GetAwaiter().GetResult()), Is.False);
            Assert.That(_service.IsAlive(second.GetAwaiter().GetResult()), Is.False);
            Assert.That(_service.IsAlive(other.GetAwaiter().GetResult()), Is.True);
            Assert.That(_service.IsAlive(unowned.GetAwaiter().GetResult()), Is.True);
            Assert.That(_service.ActiveCount, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator PausedGameClockFreezesExpiryUntilItAdvances()
        {
            var clock = new GameClock { Paused = true };
            Configure(new VfxServiceOptions { Clock = clock });
            Task<VfxHandle> play = _service.PlayAsync(CreateRequest(duration: 0.05f)).AsTask();
            yield return new WaitUntil(() => play.IsCompleted);
            VfxHandle handle = play.GetAwaiter().GetResult();

            clock.Tick(0.1f);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(clock.TotalSeconds, Is.Zero);
            Assert.That(_service.IsAlive(handle), Is.True);

            clock.Paused = false;
            clock.Tick(0.1f);
            yield return null;
            yield return null;
            Assert.That(_service.IsAlive(handle), Is.False);
        }

        private void Configure(VfxServiceOptions options)
        {
            _service.Dispose();
            _service = new UnityVfxService(new Assets(_prefab), null, options);
        }

        private static VfxPlayRequest CreateRequest(object owner = null, float duration = 3f) =>
            new VfxPlayRequest(new AssetKey("vfx"), Vector3.zero, Quaternion.identity, durationOverride: duration, owner: owner);

        /// <summary>为特效池提供测试预制体租约。</summary>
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
