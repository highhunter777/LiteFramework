using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Localization.Core.Contracts
{
    /// <summary>提供语言切换、词条查询及格式化。</summary>
    public interface ILocalizationService
    {
        string CurrentLocale { get; }
        string SourceLocale { get; }
        int MissingKeyCount { get; }
        event Action<string> LocaleChanged;

        ValueTask SetLocaleAsync(string locale, CancellationToken ct = default);
        bool TryGet(string key, out string value);
        string Get(string key);
        string Format(string key, params object[] args);
        string FormatRaw(string key, params object[] args);
        string FormatPlural(string key, long count, params object[] args);
    }
}
