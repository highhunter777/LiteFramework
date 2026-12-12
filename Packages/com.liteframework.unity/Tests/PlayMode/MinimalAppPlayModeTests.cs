using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Boot;
using LiteFramework.Core.Clock;
using LiteFramework.Samples.MinimalApp;
using LiteFramework.Unity.Asset;
using LiteFramework.Unity.Host;
using LiteFramework.Unity.Scene;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace LiteFramework.Unity.Tests
{
    /// <summary>
    /// 验证最小应用的启动、关闭、帧驱动和场景加载。
    /// </summary>
    public sealed class MinimalAppPlayModeTests
    {
        [UnityTest]
        public IEnumerator MinimalAppBootsReusesItsPrefabAndClosesThePool()
        {
            var owner = new GameObject("MinimalApp host");
            try
            {
                var host = owner.AddComponent<MinimalAppHost>();
                yield return Until(() => host.IsStarted);
                var pool = host.Pool;
                var first = pool.Rent();
                pool.Return(first);
                var second = pool.Rent();
                Assert.That(second, Is.SameAs(first));
                Assert.That(second.activeSelf, Is.True);
                pool.Return(second);

                Task shutdown = host.ShutdownAsync();
                Assert.That(host.ShutdownAsync(), Is.SameAs(shutdown));
                yield return Finish(shutdown);
                Assert.That(host.IsClosing, Is.True);
                Assert.That(host.IsStarted, Is.False);
                Assert.Throws<ObjectDisposedException>(() => pool.Rent());
                yield return null;
                Assert.That(first == null, Is.True);
            }
            finally { Object.Destroy(owner); }
        }

        [UnityTest]
        public IEnumerator HostDispatchesEachPhaseToTheSameServiceAndAwaitsCleanup()
        {
            var owner = new GameObject("Tick host");
            try
            {
                var host = owner.AddComponent<FrameTestHost>();
                yield return Until(() => host.IsStarted && host.Counter.Update > 0 &&
                    host.Counter.LateUpdate > 0 && host.Counter.FixedUpdate > 0);

                var before = (host.Counter.Update, host.Counter.LateUpdate, host.Counter.FixedUpdate);
                var shutdown = host.ShutdownAsync();
                Assert.That(host.Cleanup, Is.EqualTo(new[] { "async start" }));
                yield return null;
                Assert.That(shutdown.IsCompleted, Is.False);
                Assert.That((host.Counter.Update, host.Counter.LateUpdate, host.Counter.FixedUpdate), Is.EqualTo(before));
                host.Dispatcher.Post(() => host.FinishCleanup.SetResult(true));
                yield return Finish(shutdown);
                Assert.That(host.Cleanup, Is.EqualTo(new[] { "async start", "async end", "sync" }));
            }
            finally { Object.Destroy(owner); }
        }

        [UnityTest]
        public IEnumerator ResourcesLoadsByRequestedTypeAndReportsAnIncompatibleTypeAsMissing()
        {
            using var assets = new ResourcesAssetService();
            var path = new AssetKey("MinimalApp/BootstrapCube");
            var prefab = assets.LoadAsync<GameObject>(path).AsTask();
            var texture = assets.TryLoadAsync<Texture2D>(path).AsTask();
            yield return Finish(prefab);
            yield return Finish(texture);
            using var lease = prefab.Result;
            Assert.That(lease.Asset, Is.Not.Null);
            Assert.That(texture.Result.Found, Is.False);
            Assert.That(texture.Result.Lease, Is.Null);
        }

        [UnityTest]
        public IEnumerator AdditiveSceneUsesPerLoadProgressAndSupportsEventOnlyCompletion()
        {
            using var scenes = new UnitySceneService();
            var sceneKey = new AssetKey("SampleScene");
            int baseline = SceneManager.loadedSceneCount;
            var progress = new SceneProgress();
            yield return Finish(scenes.LoadAdditiveAsync(sceneKey, progress));
            Assert.That(SceneManager.loadedSceneCount, Is.EqualTo(baseline + 1));
            Assert.That(progress.Values[0], Is.Zero);
            Assert.That(progress.Values[progress.Values.Count - 1], Is.EqualTo(1));
            Assert.That(progress.Values, Is.Ordered);
            yield return Finish(scenes.UnloadAdditiveAsync(sceneKey));
            Assert.That(SceneManager.loadedSceneCount, Is.EqualTo(baseline));

            yield return Finish(scenes.LoadAdditiveAsync(sceneKey));
            Assert.That(SceneManager.loadedSceneCount, Is.EqualTo(baseline + 1));
            scenes.ReleaseAll();
            yield return Until(() => SceneManager.loadedSceneCount == baseline);
        }

        [UnityTest]
        public IEnumerator CancelledAdditiveLoadCleansUpItsSceneBeforeCompleting()
        {
            using var scenes = new UnitySceneService();
            using var cancellation = new CancellationTokenSource();
            int baseline = SceneManager.loadedSceneCount;
            var load = scenes.LoadAdditiveAsync(new AssetKey("SampleScene"), ct: cancellation.Token);
            cancellation.Cancel();
            yield return Until(() => load.IsCompleted);
            Assert.That(load.IsCanceled, Is.True);
            Assert.That(SceneManager.loadedSceneCount, Is.EqualTo(baseline));
        }

        private static IEnumerator Until(Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + 10f;
            while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(condition(), Is.True, "The Unity operation did not finish before its deadline.");
        }

        private static IEnumerator Finish(Task task)
        {
            yield return Until(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        /// <summary>
        /// 收集场景服务报告的进度。
        /// </summary>
        private sealed class SceneProgress : IProgress<float>
        {
            public readonly List<float> Values = new();
            public void Report(float value) => Values.Add(value);
        }
    }

    /// <summary>
    /// 为帧驱动测试注册各阶段的计数器。
    /// </summary>
    public sealed class FrameTestHost : AppHostBase
    {
        public readonly PhaseCounter Counter = new();
        public readonly List<string> Cleanup = new();
        public readonly TaskCompletionSource<bool> FinishCleanup = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void ConfigureBoot(AppHostContext context)
        {
            context.AddTickable(Counter);
            context.AddLateTickable(Counter);
            context.AddFixedTickable(Counter);
            context.Lifetime.Own(() => Cleanup.Add("sync"));
            context.Lifetime.OwnAsync(async () =>
            {
                Cleanup.Add("async start");
                await FinishCleanup.Task;
                Cleanup.Add("async end");
            });
        }

        /// <summary>
        /// 分别记录逐帧、帧末及物理更新的调用次数。
        /// </summary>
        public sealed class PhaseCounter : ITickable, ILateTickable, IFixedTickable
        {
            public int Update { get; private set; }
            public int LateUpdate { get; private set; }
            public int FixedUpdate { get; private set; }
            public void Tick(float deltaTime) => Update++;
            public void LateTick(float deltaTime) => LateUpdate++;
            public void FixedTick(float deltaTime) => FixedUpdate++;
        }
    }
}
