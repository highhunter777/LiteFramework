using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using NUnit.Framework;

namespace LiteFramework.UI.Mvvm.Tests
{
    /// <summary>验证缓存窗口重开时重新绑定 ViewModel，并释放前一轮展示的订阅。</summary>
    public sealed class MvvmLifecycleTests
    {
        [Test]
        public void CachedViewRebindsToANewModelAndReleasesOldSubscriptions()
        {
            var calls = new List<string>();
            var view = new View(calls);
            var backend = new Backend(view);
            var registry = new UiWindowRegistry();
            registry.Register(new UiWindowDescriptor("main", new AssetKey("prefab"), cachePolicy: UiCachePolicy.Lru));
            var factory = new MvvmControllerFactory();
            factory.Register("main", () => new Model(calls));
            using var service = new UiService(registry, backend, controllerFactory: factory);

            UiWindowHandle first = service.OpenAsync("main", "首次").GetAwaiter().GetResult();
            Model firstModel = view.Model;
            Assert.That(firstModel.Navigation, Is.SameAs(service));
            Assert.That(firstModel.Token.IsCancellationRequested, Is.False);
            Assert.That(view.Text, Is.EqualTo("首次"));
            Assert.That(service.CloseAsync(first).GetAwaiter().GetResult(), Is.True);
            Assert.That(firstModel.Token.IsCancellationRequested, Is.True);
            Assert.That(firstModel.IsDisposed, Is.True);
            Assert.That(view.Model, Is.Null);
            firstModel.Text.Value = "已解绑";
            Assert.That(view.Text, Is.EqualTo("首次"));
            Assert.That(calls, Is.EqualTo(new[] { "绑定", "显示", "隐藏", "解绑", "释放" }));

            UiWindowHandle second = service.OpenAsync("main", "重开").GetAwaiter().GetResult();
            Assert.That(second.Generation, Is.GreaterThan(first.Generation));
            Assert.That(view.Model, Is.Not.SameAs(firstModel));
            Assert.That(view.Model.Token, Is.Not.EqualTo(firstModel.Token));
            Assert.That(view.Text, Is.EqualTo("重开"));
            Assert.That(backend.Created, Is.EqualTo(1));
            Assert.That(service.CloseAsync(second).GetAwaiter().GetResult(), Is.True);
        }

        [Test]
        public void FailedViewBindingStillUnbindsAndDisposesModel()
        {
            var calls = new List<string>();
            var view = new View(calls, true);
            var backend = new Backend(view);
            var registry = new UiWindowRegistry();
            registry.Register(new UiWindowDescriptor("main", new AssetKey("prefab")));
            var factory = new MvvmControllerFactory();
            var model = new Model(calls);
            factory.Register("main", () => model);
            using var service = new UiService(registry, backend, controllerFactory: factory);

            Assert.Throws<InvalidOperationException>(() => service.OpenAsync("main", "首次").GetAwaiter().GetResult());
            Assert.That(calls, Is.EqualTo(new[] { "绑定", "解绑", "释放" }));
            Assert.That(model.Scope.Count, Is.Zero);
            Assert.That(model.IsDisposed, Is.True);
            Assert.That(backend.Destroyed, Is.EqualTo(1));
        }

        private sealed class Model : ViewModelBase<string>
        {
            private readonly List<string> _calls;

            public Model(List<string> calls) => _calls = calls;

            public BindableProperty<string> Text { get; } = new BindableProperty<string>();
            public string Argument => Args;
            public CancellationToken Token { get; private set; }
            public IUiNavigator Navigation { get; private set; }

            protected override ValueTask OnShowAsync(CancellationToken ct)
            {
                Token = DisplayToken;
                Navigation = Navigator;
                _calls.Add("显示");
                Text.Value = Args;
                return default;
            }

            protected override ValueTask OnHideAsync(CancellationToken ct)
            {
                Assert.That(DisplayToken.IsCancellationRequested, Is.True);
                _calls.Add("隐藏");
                return default;
            }

            protected override void OnDispose()
            {
                Assert.That(Scope.Count, Is.Zero);
                _calls.Add("释放");
            }
        }

        private sealed class View : IMvvmView<Model>, IUiViewInstance
        {
            private readonly List<string> _calls;
            private readonly bool _failBind;

            public View(List<string> calls, bool failBind = false)
            {
                _calls = calls;
                _failBind = failBind;
            }

            public Model Model { get; private set; }
            public string Text { get; private set; }
            public object ViewRoot => this;

            public void Bind(Model model)
            {
                _calls.Add("绑定");
                Assert.That(model.Argument, Is.Not.Empty);
                Model = model;
                model.Text.Bind(value => Text = value, model.Scope);
                if (_failBind) throw new InvalidOperationException("视图绑定失败。");
            }

            public void Unbind()
            {
                _calls.Add("解绑");
                Model = null;
            }

            public void SetLayerAndOrder(UiLayer layer, int order) { }
            public void SetVisible(bool visible, bool occluded) { }
            public void SetInteractable(bool interactable) { }
            public ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct) => default;
        }

        private sealed class Backend : IUiViewBackend
        {
            private readonly View _view;
            public Backend(View view) => _view = view;
            public int Created { get; private set; }
            public int Destroyed { get; private set; }

            public ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct)
            {
                Created++;
                return new ValueTask<IUiViewInstance>(_view);
            }

            public void DestroyView(IUiViewInstance view) => Destroyed++;
            public void SetGlobalInputBlocked(bool blocked) { }
        }
    }
}
