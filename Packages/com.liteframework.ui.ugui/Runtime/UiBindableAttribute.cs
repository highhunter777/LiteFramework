using System;

namespace LiteFramework.UI.Ugui
{
    /// <summary>标记可由编辑器绑定生成器扫描的视图类型。</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = true)]
    public sealed class UiBindableAttribute : Attribute { }
}
