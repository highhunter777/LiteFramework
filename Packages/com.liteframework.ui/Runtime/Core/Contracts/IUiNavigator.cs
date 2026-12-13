using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.UI.Core.Contracts
{
    /// <summary>提供窗口导航、返回键处理和缓存管理。</summary>
    public interface IUiNavigator : IDisposable
    {
        ValueTask<UiWindowHandle> OpenAsync(string key, object args = null, CancellationToken ct = default);
        ValueTask<bool> CloseAsync(UiWindowHandle handle, CancellationToken ct = default);
        ValueTask<bool> CloseByKeyAsync(string key, CancellationToken ct = default);
        /// <summary>关闭指定键的所有窗口实例并返回关闭数量。</summary>
        ValueTask<int> CloseAllByKeyAsync(string key, CancellationToken ct = default);
        ValueTask<bool> CloseTopAsync(CancellationToken ct = default);
        ValueTask<int> CloseLayerAsync(UiLayer layer, CancellationToken ct = default);
        ValueTask<int> CloseAllAsync(CancellationToken ct = default);
        IDisposable AcquireInputLock();
        IDisposable RegisterBackHandler(IBackHandler handler);
        ValueTask<bool> TryHandleBackAsync(CancellationToken ct = default);
        void ClearCache();
    }

    /// <summary>拦截返回操作，优先级越高越先执行。</summary>
    public interface IBackHandler
    {
        int Priority { get; }
        ValueTask<bool> OnBackAsync(CancellationToken ct);
    }

    /// <summary>接收由窗口或控件发出的反馈键。</summary>
    public interface IUiFeedbackSink
    {
        void PlayCue(string cueId);
    }
}
