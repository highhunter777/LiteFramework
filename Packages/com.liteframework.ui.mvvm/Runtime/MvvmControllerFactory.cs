using System;
using System.Collections.Generic;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Mvvm
{
    /// <summary>按窗口键装配 ViewModel 与对应的强类型视图。</summary>
    public sealed class MvvmControllerFactory : IUiWindowControllerFactory
    {
        private readonly Dictionary<string, Func<object, IUiWindowController>> _registrations =
            new Dictionary<string, Func<object, IUiWindowController>>(StringComparer.Ordinal);

        public void Register<TViewModel>(string key, Func<TViewModel> createViewModel,
            Func<object, IMvvmView<TViewModel>> selectView = null) where TViewModel : ViewModelBase
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("窗口键不能为空。", nameof(key));
            if (createViewModel == null) throw new ArgumentNullException(nameof(createViewModel));

            _registrations.Add(key, root =>
            {
                IMvvmView<TViewModel> view = selectView == null ? root as IMvvmView<TViewModel> : selectView(root);
                if (view == null)
                    throw new ArgumentException($"窗口 {key} 需要支持 {typeof(TViewModel).Name} 的视图。", nameof(root));

                TViewModel viewModel = createViewModel() ??
                    throw new InvalidOperationException($"窗口 {key} 的 ViewModel 工厂返回了空值。");
                return MvvmWindowController.Create(viewModel, view);
            });
        }

        public IUiWindowController Create(UiWindowContext context, IUiViewInstance view)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (view == null) throw new ArgumentNullException(nameof(view));
            return _registrations.TryGetValue(context.Descriptor.Key, out var create) ? create(view.ViewRoot) : null;
        }
    }
}
