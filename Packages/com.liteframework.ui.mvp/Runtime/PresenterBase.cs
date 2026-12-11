using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Mvp
{
    /// <summary>提供强类型被动视图与子 Presenter 的级联生命周期。</summary>
    public abstract class PresenterBase<TView> : IUiPresenter where TView : class, IUiView
    {
        private readonly List<ISubPresenter> _children = new List<ISubPresenter>();
        private UiWindowContext _context;
        private bool _binding;
        private bool _shown;
        private int _shownChildren;
        private bool _disposed;

        protected TView View { get; private set; }
        protected IUiNavigator Navigator => _context?.Navigator;
        protected CancellationToken DisplayToken => _context?.DisplayToken ?? default;

        void IUiPresenter.Bind(object view, UiWindowContext context)
        {
            ThrowIfDisposed();
            if (_context != null) throw new InvalidOperationException("Presenter 已绑定视图。");
            if (context == null) throw new ArgumentNullException(nameof(context));
            View = view as TView ?? throw new ArgumentException(
                $"需要视图 {typeof(TView).Name}，实际为 {view?.GetType().Name ?? "空"}。", nameof(view));
            _context = context;
            _binding = true;
            try { OnBind(); }
            finally { _binding = false; }
        }

        async ValueTask IUiPresenter.ShowAsync(object args, CancellationToken ct)
        {
            ThrowIfDisposed();
            if (_context == null || _binding || _shown)
                throw new InvalidOperationException("Presenter 当前无法显示。");
            ct.ThrowIfCancellationRequested();
            _shown = true;
            await ShowAsync(args, ct);
            foreach (ISubPresenter child in _children)
            {
                ct.ThrowIfCancellationRequested();
                _shownChildren++;
                await child.ShowAsync(args, ct);
            }
        }

        async ValueTask IUiPresenter.HideAsync(CancellationToken ct)
        {
            ThrowIfDisposed();
            if (!_shown) return;
            _shown = false;
            List<Exception> failures = null;
            while (_shownChildren > 0)
            {
                try { await _children[--_shownChildren].HideAsync(ct); }
                catch (Exception error) { (failures ??= new List<Exception>()).Add(error); }
            }

            if (failures == null)
            {
                await OnHideAsync(ct);
                return;
            }

            try { await OnHideAsync(ct); }
            catch (Exception error) { failures.Add(error); }
            throw new AggregateException(failures);
        }

        /// <summary>在绑定阶段注册使用指定子视图的 Presenter。</summary>
        protected void RegisterSubPresenter(ISubPresenter presenter, IUiView view)
        {
            ThrowIfDisposed();
            if (!_binding) throw new InvalidOperationException("只能在 OnBind 阶段注册子 Presenter。");
            if (presenter == null) throw new ArgumentNullException(nameof(presenter));
            if (view == null) throw new ArgumentNullException(nameof(view));
            if (ReferenceEquals(this, presenter) || _children.Contains(presenter))
                throw new InvalidOperationException("子 Presenter 只能注册一次。");

            _children.Add(presenter);
            presenter.Bind(view, _context);
        }

        /// <summary>在绑定阶段注册共享当前视图的子 Presenter。</summary>
        protected void RegisterSubPresenter(ISubPresenter presenter) => RegisterSubPresenter(presenter, View);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            List<Exception> failures = null;
            try
            {
                for (int i = _children.Count - 1; i >= 0; i--)
                {
                    try { _children[i].Dispose(); }
                    catch (Exception error) { (failures ??= new List<Exception>()).Add(error); }
                }

                if (failures == null)
                {
                    if (_context != null) OnUnbind();
                    return;
                }

                try { if (_context != null) OnUnbind(); }
                catch (Exception error) { failures.Add(error); }
                throw new AggregateException(failures);
            }
            finally
            {
                _children.Clear();
                View = null;
                _context = null;
            }
        }

        protected virtual void OnBind() { }
        protected virtual ValueTask OnShowAsync(CancellationToken ct) => default;
        protected virtual ValueTask OnHideAsync(CancellationToken ct) => default;
        protected virtual void OnUnbind() { }

        internal virtual ValueTask ShowAsync(object args, CancellationToken ct) => OnShowAsync(ct);

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
        }
    }

    /// <summary>将窗口参数以指定类型传给 Presenter 的显示钩子。</summary>
    public abstract class PresenterBase<TView, TArgs> : PresenterBase<TView> where TView : class, IUiView
    {
        protected abstract ValueTask OnShowAsync(TArgs args, CancellationToken ct);

        internal sealed override ValueTask ShowAsync(object args, CancellationToken ct)
        {
            if (args is TArgs typed) return OnShowAsync(typed, ct);
            if (args == null && default(TArgs) is null) return OnShowAsync(default, ct);
            throw new ArgumentException($"窗口参数必须为 {typeof(TArgs).Name}。", nameof(args));
        }
    }

    /// <summary>提供可随父 Presenter 级联绑定和释放的强类型子 Presenter。</summary>
    public abstract class SubPresenterBase<TView> : PresenterBase<TView>, ISubPresenter where TView : class, IUiView { }
}
