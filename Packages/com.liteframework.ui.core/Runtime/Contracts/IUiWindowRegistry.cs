namespace LiteFramework.UI.Core.Contracts
{
    /// <summary>提供窗口描述符的注册和查询。</summary>
    public interface IUiWindowRegistry
    {
        void Register(UiWindowDescriptor descriptor);
        bool TryGet(string key, out UiWindowDescriptor descriptor);
    }
}
