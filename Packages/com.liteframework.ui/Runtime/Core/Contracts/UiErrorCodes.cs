using LiteFramework.Core.Errors;

namespace LiteFramework.UI.Core.Contracts
{
    /// <summary>定义窗口配置与视图资源错误使用的错误码。</summary>
    public static class UiErrorCodes
    {
        public static readonly ErrorCode WindowNotRegistered = new ErrorCode("ui.window-not-registered");
        public static readonly ErrorCode InvalidView = new ErrorCode("ui.invalid-view");
    }
}
