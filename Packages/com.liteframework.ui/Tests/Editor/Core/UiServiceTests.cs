using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using NUnit.Framework;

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

        [Test]
        public void ParallelNavigationIsSerialized()
        {
            var backend = new FakeBackend { Delay = true };
            var registry = new UiWindowRegistry();
            registry.Register(new UiWindowDescriptor("a", new AssetKey("a")));
            using var service = new UiService(registry, backend);
            Task<UiWindowHandle> first = service.OpenAsync("a").AsTask();
            Task<UiWindowHandle> second = service.OpenAsync("a").AsTask();
            Task.WhenAll(first, second).GetAwaiter().GetResult();
            Assert.That(first.Result, Is.EqualTo(second.Result));
            Assert.That(backend.MaxActive, Is.EqualTo(1));
        }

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
            public int Created;
            public int Active;
            public int MaxActive;
            public bool Delay;
            public bool Blocked;
            public ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct)
            {
                Created++;
                Active++;
                MaxActive = Math.Max(MaxActive, Active);
                if (Delay) Thread.Sleep(10);
                Active--;
                return new ValueTask<IUiViewInstance>(new FakeView());
            }
            public void DestroyView(IUiViewInstance view) { }
            public void SetGlobalInputBlocked(bool blocked) => Blocked = blocked;
        }

        private sealed class FakeView : IUiViewInstance
        {
            public object ViewRoot => this;
            public void SetLayerAndOrder(UiLayer layer, int order) { }
            public void SetVisible(bool visible, bool occluded) { }
            public void SetInteractable(bool interactable) { }
            public ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct) => new ValueTask(Task.CompletedTask);
        }
    }
}

