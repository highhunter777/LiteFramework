using System.Threading;

namespace LiteFramework.UI.Core.Contracts
{
    /// <summary>向控制器提供当前展示的句柄、描述符与取消令牌。</summary>
    public sealed class UiWindowContext
    {
        internal UiWindowContext(UiWindowHandle handle, UiWindowDescriptor descriptor, IUiNavigator navigator,
            CancellationToken displayToken)
        {
            Handle = handle;
            Descriptor = descriptor;
            Navigator = navigator;
            DisplayToken = displayToken;
        }

        public UiWindowHandle Handle { get; }
        public UiWindowDescriptor Descriptor { get; }
        public IUiNavigator Navigator { get; }
        public CancellationToken DisplayToken { get; }
    }
}
