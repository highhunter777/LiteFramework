using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace LiteFramework.UI.Core.Tests
{
    /// <summary>验证 UI 核心导航、缓存、输入锁和生命周期行为。</summary>
    public sealed class UiServiceTests
    {
        [Test]
        public void OpenCloseAndSameKeyReuse()
        {
            var backend = new FakeBackend();
            var registry = new UiWindowRegistry();
            var descriptor = new UiWindowDescriptor("main", new AssetKey("main"), cachePolicy: UiCachePolicy.Lru);
            registry.Register(descriptor);
            using var service = new UiService(registry, backend);
            UiWindowHandle first = service.OpenAsync("main").AsTask().GetAwaiter().GetResult();
            UiWindowHandle second = service.OpenAsync("main").AsTask().GetAwaiter().GetResult();
            Assert.That(second, Is.EqualTo(first));
            Assert.That(service.CloseAsync(first).AsTask().GetAwaiter().GetResult(), Is.True);
            Assert.That(service.OpenAsync("main").AsTask().GetAwaiter().GetResult(), Is.Not.EqualTo(first));
            Assert.That(backend.Created, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ParallelNavigationIsSerialized() => RunAsync(async () =>
        {
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backend = new FakeBackend { CreationGate = ready.Task };
            var registry = new UiWindowRegistry();
            registry.Register(new UiWindowDescriptor("a", new AssetKey("a")));
            using var service = new UiService(registry, backend);
            Task<UiWindowHandle> first = service.OpenAsync("a").AsTask();
            Task<UiWindowHandle> second = service.OpenAsync("a").AsTask();
            Assert.That(first.IsCompleted || second.IsCompleted, Is.False);
            ready.SetResult(true);
            UiWindowHandle[] handles = await Task.WhenAll(first, second);
            Assert.That(handles[0], Is.EqualTo(handles[1]));
            Assert.That(backend.Views.Count, Is.EqualTo(1));
        });

        [UnityTest]
        public IEnumerator MultipleInstancesStackInOpenOrderAndCloseByHandleOrKey() => RunAsync(async () =>
        {
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backend = new FakeBackend { CreationGate = ready.Task };
            var registry = new UiWindowRegistry();
            registry.Register(new UiWindowDescriptor("toast", new AssetKey("toast"), UiLayer.Top, allowMultiple: true));
            registry.Register(new UiWindowDescriptor("other", new AssetKey("other"), UiLayer.Top));
            using IUiNavigator service = new UiService(registry, backend);
            Task<UiWindowHandle> first = service.OpenAsync("toast").AsTask();
            Task<UiWindowHandle> second = service.OpenAsync("toast").AsTask();
            Task<UiWindowHandle> third = service.OpenAsync("toast").AsTask();
            Assert.That(first.IsCompleted || second.IsCompleted || third.IsCompleted, Is.False);
            ready.SetResult(true);
            UiWindowHandle[] handles = await Task.WhenAll(first, second, third);
            UiWindowHandle other = await service.OpenAsync("other");

            Assert.That(handles, Is.Unique);
            Assert.That(backend.Views[0].Order, Is.LessThan(backend.Views[1].Order));
            Assert.That(backend.Views[1].Order, Is.LessThan(backend.Views[2].Order));
            Assert.That(await service.CloseAsync(handles[1]), Is.True);
            Assert.That(await service.CloseAsync(handles[1]), Is.False);
            Assert.That(backend.Destroyed, Is.EqualTo(new[] { backend.Views[1] }));
            Assert.That(await service.CloseAllByKeyAsync("toast"), Is.EqualTo(2));
            Assert.That(backend.Destroyed, Is.EqualTo(new[] { backend.Views[1], backend.Views[2], backend.Views[0] }));
            Assert.That(await service.CloseAllByKeyAsync("toast"), Is.Zero);
            Assert.That(await service.CloseAsync(other), Is.True);
        });

        [Test]
        public void InputLocksAreReferenceCounted()
        {
            var backend = new FakeBackend();
            var registry = new UiWindowRegistry();
            using var service = new UiService(registry, backend);
            IDisposable first = service.AcquireInputLock();
            IDisposable second = service.AcquireInputLock();
            Assert.That(backend.Blocked, Is.True);
            first.Dispose();
            Assert.That(backend.Blocked, Is.True);
            second.Dispose();
            Assert.That(backend.Blocked, Is.False);
        }

        [Test]
        public void BackHandlersUsePriorityAndFallThrough()
        {
            var backend = new FakeBackend();
            var registry = new UiWindowRegistry();
            registry.Register(new UiWindowDescriptor("a", new AssetKey("a")));
            using var service = new UiService(registry, backend);
            var calls = new List<int>();
            service.RegisterBackHandler(new Handler(1, false, calls));
            service.RegisterBackHandler(new Handler(2, true, calls));
            Assert.That(service.TryHandleBackAsync().AsTask().GetAwaiter().GetResult(), Is.True);
            Assert.That(calls, Is.EqualTo(new[] { 2 }));
            using IDisposable lockToken = service.AcquireInputLock();
            Assert.That(service.TryHandleBackAsync().AsTask().GetAwaiter().GetResult(), Is.True);
            Assert.That(calls, Is.EqualTo(new[] { 2 }));
        }

        private static IEnumerator RunAsync(Func<Task> action)
        {
            Task task = action();
            while (!task.IsCompleted) yield return null;
            task.GetAwaiter().GetResult();
        }

        private sealed class Handler : IBackHandler
        {
            private readonly bool _result;
            private readonly List<int> _calls;
            public Handler(int priority, bool result, List<int> calls) { Priority = priority; _result = result; _calls = calls; }
            public int Priority { get; }
            public ValueTask<bool> OnBackAsync(CancellationToken ct) { _calls.Add(Priority); return new ValueTask<bool>(_result); }
        }

        private sealed class FakeBackend : IUiViewBackend
        {
            public readonly List<FakeView> Views = new();
            public readonly List<IUiViewInstance> Destroyed = new();
            public int Created => Views.Count;
            public Task CreationGate = Task.CompletedTask;
            public bool Blocked;
            public async ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct)
            {
                await CreationGate;
                var view = new FakeView();
                Views.Add(view);
                return view;
            }
            public void DestroyView(IUiViewInstance view) => Destroyed.Add(view);
            public void SetGlobalInputBlocked(bool blocked) => Blocked = blocked;
        }

        private sealed class FakeView : IUiViewInstance
        {
            public object ViewRoot => this;
            public int Order { get; private set; }
            public void SetLayerAndOrder(UiLayer layer, int order) => Order = order;
            public void SetVisible(bool visible, bool occluded) { }
            public void SetInteractable(bool interactable) { }
            public ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct) => new ValueTask(Task.CompletedTask);
        }
    }
}

