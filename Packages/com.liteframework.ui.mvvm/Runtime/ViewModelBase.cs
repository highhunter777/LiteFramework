using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Mvvm
{
    /// <summary>管理一轮窗口展示中的绑定域、导航上下文和 ViewModel 生命周期。</summary>
    public abstract class ViewModelBase : IDisposable
    {
        private UiWindowContext _context;

        public BindingScope Scope { get; } = new BindingScope();
        public bool IsDisposed { get; private set; }
        protected IUiNavigator Navigator => _context?.Navigator;
        protected CancellationToken DisplayToken => _context?.DisplayToken ?? default;

        internal void Attach(UiWindowContext context, object args)
        {
            ThrowIfDisposed();
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (_context != null) throw new InvalidOperationException("ViewModel 已关联窗口。");
            SetArguments(args);
            _context = context;
        }

        internal ValueTask ShowAsync(CancellationToken ct)
        {
            ThrowIfDisposed();
            return OnShowAsync(ct);
        }

        internal ValueTask HideAsync(CancellationToken ct)
        {
            ThrowIfDisposed();
            return OnHideAsync(ct);
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            try { Scope.Dispose(); }
            finally
            {
                try { OnDispose(); }
                finally { _context = null; }
            }
        }

        protected virtual ValueTask OnShowAsync(CancellationToken ct) => default;
        protected virtual ValueTask OnHideAsync(CancellationToken ct) => default;
        protected virtual void OnDispose() { }

        internal virtual void SetArguments(object args) { }

        private void ThrowIfDisposed()
        {
            if (IsDisposed) throw new ObjectDisposedException(GetType().Name);
        }
    }

    /// <summary>在视图绑定前提供强类型窗口参数。</summary>
    public abstract class ViewModelBase<TArgs> : ViewModelBase
    {
        protected TArgs Args { get; private set; }

        internal sealed override void SetArguments(object args) => Args = MvvmArgument<TArgs>.Read(args);
    }
}
