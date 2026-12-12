using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Localization.Core.Contracts
{
    /// <summary>按规范化语言标签加载词条，缺失词表时返回空字典。</summary>
    public interface ILocalizationSource
    {
        ValueTask<IReadOnlyDictionary<string, string>> LoadAsync(string locale, CancellationToken ct);
    }
}
