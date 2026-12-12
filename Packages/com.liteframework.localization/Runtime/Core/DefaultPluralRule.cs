using System;
using System.Collections.Concurrent;
using LiteFramework.Localization.Core.Contracts;

namespace LiteFramework.Localization.Core
{
    /// <summary>按最长匹配语言前缀选择规则，默认仅将一归入单数。</summary>
    public sealed class DefaultPluralRule : IPluralRule
    {
        private readonly ConcurrentDictionary<string, IPluralRule> _rules = new(StringComparer.Ordinal);

        public void Register(string languagePrefix, IPluralRule rule)
        {
            if (rule == null) throw new ArgumentNullException(nameof(rule));
            if (ReferenceEquals(rule, this)) throw new ArgumentException("不能注册自身。", nameof(rule));
            _rules[LocaleCode.Parse(languagePrefix)] = rule;
        }

        public PluralCategory Select(string locale, long count)
        {
            foreach (string candidate in LocaleCode.GetFallbackChain(locale, locale))
                if (_rules.TryGetValue(candidate, out IPluralRule rule)) return rule.Select(locale, count);

            return count == 1 ? PluralCategory.One : PluralCategory.Other;
        }
    }
}
