using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using NUnit.Framework;

namespace LiteFramework.UI.Mvp.Tests
{
    /// <summary>验证窗口服务驱动 Presenter 与子 Presenter 的展示生命周期。</summary>
    public sealed class MvpLifecycleTests
    {
        [Test]
        public void CachedViewGetsANewPresenterAndDisplayToken()
        {
            var calls = new List<string>();
            var view = new TestView();
            var backend = new Backend(new ViewInstance(view));
            var factory = new MvpControllerFactory();
            var presenters = new List<Presenter>();
            factory.Register("main", () =>
            {
                var presenter = new Presenter(calls);
                presenters.Add(presenter);
                return presenter;
            }, root => ((ViewInstance)root).View);

            using var service = new UiService(CreateRegistry(), backend, controllerFactory: factory);
            UiWindowHandle first = service.OpenAsync("main", 7).GetAwaiter().GetResult();
            Assert.That(presenters[0].Token.CanBeCanceled, Is.True);
            Assert.That(presenters[0].Token.IsCancellationRequested, Is.False);
            Assert.That(presenters[0].Navigation, Is.SameAs(service));
            Assert.That(view.Value, Is.EqualTo(7));
            Assert.That(service.CloseAsync(first).GetAwaiter().GetResult(), Is.True);
            Assert.That(presenters[0].Token.IsCancellationRequested, Is.True);
            Assert.That(calls, Is.EqualTo(new[] { "父绑定", "子绑定", "父显示", "子显示", "子隐藏", "父隐藏", "子解绑", "父解绑" }));

            UiWindowHandle second = service.OpenAsync("main", 12).GetAwaiter().GetResult();
            Assert.That(second.Generation, Is.GreaterThan(first.Generation));
            Assert.That(presenters[1].Token, Is.Not.EqualTo(presenters[0].Token));
            Assert.That(presenters[1].Token.IsCancellationRequested, Is.False);
            Assert.That(view.Value, Is.EqualTo(12));
            Assert.That(backend.Created, Is.EqualTo(1));
            Assert.That(service.CloseAsync(second).GetAwaiter().GetResult(), Is.True);
        }

        [Test]
        public void MismatchedViewFailsAndReleasesTheInstance()
        {
            var backend = new Backend(new object());
            var factory = new MvpControllerFactory();
            factory.Register("main", () => new Presenter(new List<string>()));
            using var service = new UiService(CreateRegistry(), backend, controllerFactory: factory);

            var error = Assert.Throws<ArgumentException>(() => service.OpenAsync("main", 7).GetAwaiter().GetResult());
            Assert.That(error.Message, Does.Contain(nameof(TestView)));
            Assert.That(backend.Destroyed, Is.EqualTo(1));
        }

        [Test]
        public void ChildHideFailureStillHidesParentAndUnbindsBoth()
        {
            var calls = new List<string>();
            var backend = new Backend(new TestView());
            var factory = new MvpControllerFactory();
            factory.Register("main", () => new Presenter(calls, true));
            using var service = new UiService(CreateRegistry(), backend, controllerFactory: factory);

            UiWindowHandle handle = service.OpenAsync("main", 7).GetAwaiter().GetResult();
            var error = Assert.Throws<AggregateException>(() => service.CloseAsync(handle).GetAwaiter().GetResult());
            Assert.That(error.InnerExceptions, Has.Count.EqualTo(1));
            Assert.That(calls, Is.EqualTo(new[] { "父绑定", "子绑定", "父显示", "子显示", "子隐藏", "父隐藏", "子解绑", "父解绑" }));
        }

        private static UiWindowRegistry CreateRegistry()
        {
            var registry = new UiWindowRegistry();
            registry.Register(new UiWindowDescriptor("main", new AssetKey("prefab"), cachePolicy: UiCachePolicy.Lru));
            return registry;
        }

        private sealed class TestView : IUiView
        {
            public int Value { get; set; }
        }

        private sealed class Presenter : PresenterBase<TestView, int>
        {
            private readonly List<string> _calls;
            private readonly bool _failHide;

            public Presenter(List<string> calls, bool failHide = false)
            {
                _calls = calls;
                _failHide = failHide;
            }

            public CancellationToken Token { get; private set; }
            public IUiNavigator Navigation { get; private set; }

            protected override void OnBind()
            {
                Token = DisplayToken;
                Navigation = Navigator;
                _calls.Add("父绑定");
                RegisterSubPresenter(new Child(_calls, _failHide));
            }

            protected override ValueTask OnShowAsync(int args, CancellationToken ct)
            {
                _calls.Add("父显示");
                View.Value = args;
                return default;
            }

            protected override ValueTask OnHideAsync(CancellationToken ct)
            {
                Assert.That(DisplayToken.IsCancellationRequested, Is.True);
                _calls.Add("父隐藏");
                return default;
            }

            protected override void OnUnbind() => _calls.Add("父解绑");
        }

        private sealed class Child : SubPresenterBase<TestView>
        {
            private readonly List<string> _calls;
            private readonly bool _failHide;

            public Child(List<string> calls, bool failHide)
            {
                _calls = calls;
                _failHide = failHide;
            }

            protected override void OnBind()
            {
                Assert.That(Navigator, Is.Not.Null);
                Assert.That(DisplayToken.CanBeCanceled, Is.True);
                _calls.Add("子绑定");
            }

            protected override ValueTask OnShowAsync(CancellationToken ct)
            {
                Assert.That(View.Value, Is.Positive);
                _calls.Add("子显示");
                return default;
            }

            protected override ValueTask OnHideAsync(CancellationToken ct)
            {
                Assert.That(DisplayToken.IsCancellationRequested, Is.True);
                _calls.Add("子隐藏");
                if (_failHide) throw new InvalidOperationException("子 Presenter 隐藏失败。");
                return default;
            }

            protected override void OnUnbind() => _calls.Add("子解绑");
        }

        private sealed class Backend : IUiViewBackend
        {
            private readonly object _root;

            public Backend(object root) => _root = root;

            public int Created { get; private set; }
            public int Destroyed { get; private set; }

            public ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct)
            {
                Created++;
                return new ValueTask<IUiViewInstance>(new ViewInstance(_root));
            }

            public void DestroyView(IUiViewInstance view) => Destroyed++;
            public void SetGlobalInputBlocked(bool blocked) { }
        }

        private sealed class ViewInstance : IUiViewInstance
        {
            public ViewInstance(object root) => ViewRoot = root;

            public object ViewRoot { get; }
            public TestView View => (TestView)ViewRoot;
            public void SetLayerAndOrder(UiLayer layer, int order) { }
            public void SetVisible(bool visible, bool occluded) { }
            public void SetInteractable(bool interactable) { }
            public ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct) => default;
        }
    }
}
