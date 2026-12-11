using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Mvvm
{
    /// <summary>定义视图与强类型 ViewModel 的绑定和解绑操作。</summary>
    public interface IMvvmView<in TViewModel> where TViewModel : ViewModelBase
    {
        void Bind(TViewModel viewModel);
        void Unbind();
    }

    /// <summary>将 ViewModel 和视图绑定的生命周期接入窗口展示流程。</summary>
    public sealed class MvvmWindowController : IUiWindowController
    {
        private ViewModelBase _viewModel;
        private Action _bind;
        private Action _unbind;
        private bool _bindingStarted;
        private bool _shown;

        private MvvmWindowController(ViewModelBase viewModel, Action bind, Action unbind)
        {
            _viewModel = viewModel;
            _bind = bind;
            _unbind = unbind;
        }

        public static MvvmWindowController Create<TViewModel>(TViewModel viewModel, IMvvmView<TViewModel> view)
            where TViewModel : ViewModelBase
        {
            if (viewModel == null) throw new ArgumentNullException(nameof(viewModel));
            if (view == null) throw new ArgumentNullException(nameof(view));
            return new MvvmWindowController(viewModel, () => view.Bind(viewModel), view.Unbind);
        }

        public ValueTask OnOpenAsync(UiWindowContext context, object args, CancellationToken ct)
        {
            ViewModelBase viewModel = GetViewModel();
            ct.ThrowIfCancellationRequested();
            viewModel.Attach(context, args);
            _bindingStarted = true;
            _bind();
            ct.ThrowIfCancellationRequested();
            _shown = true;
            return viewModel.ShowAsync(ct);
        }

        public ValueTask OnCloseAsync(UiWindowContext context, CancellationToken ct)
        {
            ViewModelBase viewModel = GetViewModel();
            if (!_shown) return default;
            _shown = false;
            return viewModel.HideAsync(ct);
        }

        public void Dispose()
        {
            ViewModelBase viewModel = _viewModel;
            if (viewModel == null) return;
            _viewModel = null;
            try { if (_bindingStarted) _unbind(); }
            finally
            {
                _bind = null;
                _unbind = null;
                viewModel.Dispose();
            }
        }

        private ViewModelBase GetViewModel() => _viewModel ?? throw new ObjectDisposedException(nameof(MvvmWindowController));
    }
}
