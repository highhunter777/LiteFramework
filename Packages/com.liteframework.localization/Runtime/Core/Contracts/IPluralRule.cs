namespace LiteFramework.Localization.Core.Contracts
{
    /// <summary>为给定语言和整数数量选择复数类别。</summary>
    public interface IPluralRule
    {
        PluralCategory Select(string locale, long count);
    }
}
