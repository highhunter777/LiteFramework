using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Mvp
{
    /// <summary>将窗口生命周期转发给一轮展示所拥有的 Presenter。</summary>
    public sealed class MvpWindowController : IUiWindowController
    {
        private IUiPresenter _presenter;
        private object _view;

        public MvpWindowController(IUiPresenter presenter, object view)
        {
            _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
            _view = view;
        }

        public ValueTask OnOpenAsync(UiWindowContext context, object args, CancellationToken ct)
        {
            IUiPresenter presenter = GetPresenter();
            ct.ThrowIfCancellationRequested();
            presenter.Bind(_view, context);
            return presenter.ShowAsync(args, ct);
        }

        public ValueTask OnCloseAsync(UiWindowContext context, CancellationToken ct) => GetPresenter().HideAsync(ct);

        public void Dispose()
        {
            IUiPresenter presenter = _presenter;
            _presenter = null;
            _view = null;
            presenter?.Dispose();
        }

        private IUiPresenter GetPresenter() => _presenter ?? throw new ObjectDisposedException(nameof(MvpWindowController));
    }
}
