using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using DG.Tweening;
using LiteFramework.Core.Asset;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using LiteFramework.UI.Ugui;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace LiteFramework.Tween.Dotween.Tests
{
    /// <summary>在运行模式中验证 Tween 等待、取消和 UGUI 窗口转场。</summary>
    public sealed class DotweenPlayModeTests
    {
        [UnityTest]
        public IEnumerator AwaitCompletesWithoutReplacingExistingCallbacks()
        {
            float value = 0f;
            int completed = 0;
            int killed = 0;
            Tweener tween = DOTween.To(() => value, next => value = next, 1f, 0.05f)
                .SetUpdate(true).OnComplete(() => completed++).OnKill(() => killed++);
            Task first = tween.AwaitAsync().AsTask();
            Task second = tween.AwaitAsync().AsTask();
            yield return WaitFor(Task.WhenAll(first, second));

            Assert.That(value, Is.EqualTo(1f));
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(killed, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator CancellationFromWorkerKillsOnUnityThread()
        {
            float value = 0f;
            int mainThread = Thread.CurrentThread.ManagedThreadId;
            int killThread = 0;
            Tweener tween = DOTween.To(() => value, next => value = next, 1f, 10f)
                .Pause().OnKill(() => killThread = Thread.CurrentThread.ManagedThreadId);
            using var source = new CancellationTokenSource();
            Task wait = tween.AwaitAsync(source.Token).AsTask();
            Task cancel = Task.Run(() => source.Cancel());
            yield return WaitFor(cancel);
            yield return WaitFor(wait, expectCancellation: true);

            Assert.That(tween.IsActive(), Is.False);
            Assert.That(killThread, Is.EqualTo(mainThread));
            Assert.That(value, Is.Zero);
        }

        [UnityTest]
        public IEnumerator CancellationCanCompleteTheTweenBeforeKillingIt()
        {
            float value = 0f;
            Tweener tween = DOTween.To(() => value, next => value = next, 1f, 10f).Pause();
            using var source = new CancellationTokenSource();
            Task wait = tween.AwaitAsync(source.Token, completeOnCancel: true).AsTask();
            source.Cancel();
            yield return WaitFor(wait, expectCancellation: true);

            Assert.That(tween.IsActive(), Is.False);
            Assert.That(value, Is.EqualTo(1f));
        }

        [UnityTest]
        public IEnumerator BackendUsesInjectedTransitionAndHonorsPrefabTransition()
        {
            GameObject root = new GameObject("画布", typeof(RectTransform), typeof(Canvas));
            GameObject prefab = new GameObject("窗口", typeof(RectTransform), typeof(CanvasGroup));
            var rect = (RectTransform)prefab.transform;
            Vector3 scale = new Vector3(1.2f, 0.8f, 1f);
            Vector2 position = new Vector2(19f, 25f);
            rect.localScale = scale;
            rect.anchoredPosition = position;
            float timeScale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                var assets = new PrefabAssets(prefab);
                GameObject instance = null;
                using var backend = new UguiViewBackend(assets, root.GetComponent<Canvas>(), window =>
                {
                    instance = window;
                    return DotweenUiTransitionFactory.Create(window);
                });
                var registry = new UiWindowRegistry();
                registry.Register(new UiWindowDescriptor("main", new AssetKey("prefab"), cachePolicy: UiCachePolicy.Lru));
                using var service = new UiService(registry, backend);

                Task<UiWindowHandle> open = service.OpenAsync("main").AsTask();
                if (open.IsFaulted) open.GetAwaiter().GetResult();
                Assert.That(open.IsCompleted, Is.False);
                Assert.That(instance.GetComponent<DotweenUiTransition>(), Is.Not.Null);
                Assert.That(DotweenUiTransitionFactory.Create(instance), Is.SameAs(instance.GetComponent<DotweenUiTransition>()));
                CanvasGroup group = instance.GetComponent<CanvasGroup>();
                Assert.That(group.interactable, Is.False);
                yield return WaitFor(open);
                Assert.That(group.alpha, Is.EqualTo(1f));
                Assert.That(group.interactable, Is.True);
                Assert.That(instance.transform.localScale, Is.EqualTo(scale));
                Assert.That(((RectTransform)instance.transform).anchoredPosition, Is.EqualTo(position));

                Task<bool> close = service.CloseAsync(open.Result).AsTask();
                if (close.IsFaulted) close.GetAwaiter().GetResult();
                Assert.That(close.IsCompleted, Is.False);
                yield return WaitFor(close);
                Assert.That(close.Result, Is.True);
                Assert.That(group.alpha, Is.Zero);
                Assert.That(instance.GetComponent<Canvas>().enabled, Is.False);
                Assert.That(instance.transform.localScale, Is.EqualTo(scale));
                Assert.That(((RectTransform)instance.transform).anchoredPosition, Is.EqualTo(position));
                service.ClearCache();
                Assert.That(assets.Releases, Is.EqualTo(1));

                var custom = prefab.AddComponent<UguiCanvasTransition>();
                Assert.That(DotweenUiTransitionFactory.Create(prefab), Is.SameAs(custom));
                Task<IUiViewInstance> create = backend.CreateViewAsync(
                    new UiWindowDescriptor("custom", new AssetKey("prefab")), default).AsTask();
                yield return WaitFor(create);
                try
                {
                    var customWindow = (GameObject)create.Result.ViewRoot;
                    Assert.That(customWindow.GetComponent<UguiCanvasTransition>(), Is.Not.Null);
                    Assert.That(customWindow.GetComponent<DotweenUiTransition>(), Is.Null);
                    Assert.That(customWindow, Is.Not.SameAs(instance));
                }
                finally { backend.DestroyView(create.Result); }
                Assert.That(assets.Releases, Is.EqualTo(2));
            }
            finally
            {
                Time.timeScale = timeScale;
                Object.Destroy(prefab);
                Object.Destroy(root);
            }
        }

        [UnityTest]
        public IEnumerator TransitionRestoresEndStateWhenCanceledOrDestroyed()
        {
            GameObject root = new GameObject("窗口", typeof(RectTransform), typeof(CanvasGroup));
            CanvasGroup group = root.GetComponent<CanvasGroup>();
            var rect = (RectTransform)root.transform;
            Vector3 scale = new Vector3(1.2f, 0.8f, 1f);
            Vector2 position = new Vector2(19f, 25f);
            rect.localScale = scale;
            rect.anchoredPosition = position;
            var transition = (DotweenUiTransition)DotweenUiTransitionFactory.Create(root);
            try
            {
                using var source = new CancellationTokenSource();
                Task enter = transition.PlayAsync(UiTransitionPhase.Enter, source.Token).AsTask();
                source.Cancel();
                yield return WaitFor(enter, expectCancellation: true);
                Assert.That(group.alpha, Is.EqualTo(1f));
                Assert.That(rect.localScale, Is.EqualTo(scale));
                Assert.That(rect.anchoredPosition, Is.EqualTo(position));

                Task exit = transition.PlayAsync(UiTransitionPhase.Exit, default).AsTask();
                Object.Destroy(transition);
                yield return WaitFor(exit, expectCancellation: true);
                Assert.That(group.alpha, Is.Zero);
                Assert.That(rect.localScale, Is.EqualTo(scale));
                Assert.That(rect.anchoredPosition, Is.EqualTo(position));
            }
            finally { Object.Destroy(root); }
        }

        private static IEnumerator WaitFor(Task task, bool expectCancellation = false)
        {
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!task.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(task.IsCompleted, Is.True, "异步操作未在限定时间内完成。");
            if (expectCancellation) Assert.That(task.IsCanceled, Is.True, task.Exception?.ToString());
            else task.GetAwaiter().GetResult();
        }

        private sealed class PrefabAssets : IAssetService
        {
            private readonly GameObject _prefab;

            public PrefabAssets(GameObject prefab) => _prefab = prefab;

            public int Releases { get; private set; }

            public ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
            {
                ct.ThrowIfCancellationRequested();
                return new ValueTask<AssetLease<T>>(new AssetLease<T>((T)(object)_prefab, () => Releases++));
            }

            public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default)
                where T : class => (true, await LoadAsync<T>(key, ct));

            public void ReleaseAll() { }
        }
    }
}
