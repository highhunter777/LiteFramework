using System;
using System.Collections.Generic;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Mvp
{
    /// <summary>按窗口键注册 Presenter 构造器和可选视图选择器。</summary>
    public sealed class MvpControllerFactory : IUiWindowControllerFactory
    {
        private readonly Dictionary<string, Registration> _registrations =
            new Dictionary<string, Registration>(StringComparer.Ordinal);

        public void Register(string key, Func<IUiPresenter> createPresenter, Func<object, IUiView> selectView = null)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("窗口键不能为空。", nameof(key));
            if (createPresenter == null) throw new ArgumentNullException(nameof(createPresenter));
            _registrations.Add(key, new Registration(createPresenter, selectView));
        }

        public IUiWindowController Create(UiWindowContext context, IUiViewInstance view)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (view == null) throw new ArgumentNullException(nameof(view));
            if (!_registrations.TryGetValue(context.Descriptor.Key, out Registration registration)) return null;
            object root = view.ViewRoot;
            object resolved = registration.SelectView == null ? root : registration.SelectView(root);
            IUiPresenter presenter = registration.CreatePresenter() ??
                throw new InvalidOperationException($"窗口 {context.Descriptor.Key} 的 Presenter 工厂返回了空值。");
            return new MvpWindowController(presenter, resolved);
        }

        private readonly struct Registration
        {
            public Registration(Func<IUiPresenter> createPresenter, Func<object, IUiView> selectView)
            {
                CreatePresenter = createPresenter;
                SelectView = selectView;
            }

            public Func<IUiPresenter> CreatePresenter { get; }
            public Func<object, IUiView> SelectView { get; }
        }
    }
}
