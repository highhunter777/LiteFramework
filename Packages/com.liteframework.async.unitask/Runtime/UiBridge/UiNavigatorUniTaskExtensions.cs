using System.Threading;
using LiteFramework.Async.UniTask;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.Async.UniTask.UiBridge
{
    /// <summary>为界面导航操作提供 UniTask 包装。</summary>
    public static class UiNavigatorUniTaskExtensions
    {
        public static Cysharp.Threading.Tasks.UniTask<UiWindowHandle> OpenUniTaskAsync(this IUiNavigator navigator, string key, object args = null, CancellationToken ct = default) => navigator.OpenAsync(key, args, ct).AsUniTask();
        public static Cysharp.Threading.Tasks.UniTask<bool> CloseUniTaskAsync(this IUiNavigator navigator, UiWindowHandle handle, CancellationToken ct = default) => navigator.CloseAsync(handle, ct).AsUniTask();
        public static Cysharp.Threading.Tasks.UniTask<int> CloseAllUniTaskAsync(this IUiNavigator navigator, CancellationToken ct = default) => navigator.CloseAllAsync(ct).AsUniTask();
    }
}
