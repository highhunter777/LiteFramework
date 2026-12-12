using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Localization.Core.Contracts;

namespace LiteFramework.Localization.Core
{
    /// <summary>提供构造时复制的内存词表。</summary>
    public sealed class MemoryLocalizationSource : ILocalizationSource
    {
        private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _tables = new(StringComparer.Ordinal);

        internal static IReadOnlyDictionary<string, string> Empty { get; } =
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());

        public MemoryLocalizationSource(IEnumerable<KeyValuePair<string, IReadOnlyDictionary<string, string>>> tables)
        {
            if (tables == null) throw new ArgumentNullException(nameof(tables));
            foreach (var table in tables)
            {
                var entries = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var entry in table.Value) entries.Add(entry.Key, entry.Value);
                _tables.Add(LocaleCode.Parse(table.Key), new ReadOnlyDictionary<string, string>(entries));
            }
        }

        public ValueTask<IReadOnlyDictionary<string, string>> LoadAsync(string locale, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return new ValueTask<IReadOnlyDictionary<string, string>>(
                _tables.TryGetValue(LocaleCode.Parse(locale), out var table) ? table : Empty);
        }
    }
}
