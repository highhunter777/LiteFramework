using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.UI.Core.Contracts
{
    /// <summary>处理某轮展示的打开、关闭与解绑。</summary>
    public interface IUiWindowController : IDisposable
    {
        ValueTask OnOpenAsync(UiWindowContext context, object args, CancellationToken ct);
        ValueTask OnCloseAsync(UiWindowContext context, CancellationToken ct);
    }

    /// <summary>为当前展示创建控制器并关联视图。</summary>
    public interface IUiWindowControllerFactory
    {
        IUiWindowController Create(UiWindowContext context, IUiViewInstance view);
    }

    /// <summary>按注册顺序通知窗口的打开和关闭阶段。</summary>
    public interface IUiLifecycleHook
    {
        ValueTask OnBeforeOpen(UiWindowContext context, CancellationToken ct);
        ValueTask OnAfterOpen(UiWindowContext context, CancellationToken ct);
        ValueTask OnBeforeClose(UiWindowContext context, CancellationToken ct);
        ValueTask OnAfterClose(UiWindowContext context, CancellationToken ct);
    }
}
