using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Mvp
{
    /// <summary>标识由 Presenter 驱动的被动视图。</summary>
    public interface IUiView { }

    /// <summary>定义一轮窗口展示内 Presenter 的绑定、显示、隐藏和释放。</summary>
    public interface IUiPresenter : IDisposable
    {
        void Bind(object view, UiWindowContext context);
        ValueTask ShowAsync(object args, CancellationToken ct);
        ValueTask HideAsync(CancellationToken ct);
    }

    /// <summary>定义随父 Presenter 展示和释放的子 Presenter。</summary>
    public interface ISubPresenter : IUiPresenter { }
}
