namespace LiteFramework.Core.Scope
{
    /// <summary>
    /// 从作用域解析已注册的服务。
    /// </summary>
    public interface IScopeResolver
    {
        T Get<T>();
    }
}
