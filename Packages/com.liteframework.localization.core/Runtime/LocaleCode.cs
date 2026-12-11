using System;
using System.Collections.Generic;

namespace LiteFramework.Localization.Core
{
    /// <summary>解析并规范化 BCP-47 标签，生成按优先级排序的回退链。</summary>
    public static class LocaleCode
    {
        private static readonly Dictionary<string, string> Grandfathered = new(StringComparer.OrdinalIgnoreCase)
        {
            ["art-lojban"] = "jbo", ["cel-gaulish"] = "cel-gaulish",
            ["en-GB-oed"] = "en-GB-oxendict", ["i-ami"] = "ami", ["i-bnn"] = "bnn",
            ["i-default"] = "i-default", ["i-enochian"] = "i-enochian", ["i-hak"] = "hak",
            ["i-klingon"] = "tlh", ["i-lux"] = "lb", ["i-mingo"] = "i-mingo",
            ["i-navajo"] = "nv", ["i-pwn"] = "pwn", ["i-tao"] = "tao", ["i-tay"] = "tay",
            ["i-tsu"] = "tsu", ["no-bok"] = "nb", ["no-nyn"] = "nn", ["sgn-BE-FR"] = "sfb",
            ["sgn-BE-NL"] = "vgt", ["sgn-CH-DE"] = "sgg", ["zh-guoyu"] = "cmn",
            ["zh-hakka"] = "hak", ["zh-min"] = "zh-min", ["zh-min-nan"] = "nan", ["zh-xiang"] = "hsn"
        };

        public static string Parse(string locale)
        {
            if (TryParse(locale, out string canonical)) return canonical;
            throw new ArgumentException("语言标签必须符合 BCP-47。", nameof(locale));
        }

        public static bool TryParse(string locale, out string canonical)
        {
            canonical = null;
            if (string.IsNullOrEmpty(locale)) return false;
            if (Grandfathered.TryGetValue(locale, out canonical)) return true;

            string[] parts = locale.Split('-');
            foreach (string part in parts)
            {
                if (part.Length is < 1 or > 8) return false;
                foreach (char c in part)
                    if (!IsLetter(c) && !IsDigit(c) && !(c is >= 'A' and <= 'Z')) return false;
            }
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].ToLowerInvariant();

            int index = 0;
            if (parts[0] != "x")
            {
                int languageLength = parts[0].Length;
                if (languageLength < 2 || !All(parts[0], IsLetter)) return false;
                index++;
                if (languageLength <= 3)
                    while (index <= 3 && index < parts.Length && parts[index].Length == 3 &&
                        All(parts[index], IsLetter)) index++;

                if (index < parts.Length && parts[index].Length == 4 && All(parts[index], IsLetter))
                {
                    string script = parts[index];
                    parts[index++] = char.ToUpperInvariant(script[0]) + script.Substring(1);
                }
                if (index < parts.Length && IsRegion(parts[index]))
                {
                    parts[index] = parts[index].ToUpperInvariant();
                    index++;
                }

                var variants = new HashSet<string>(StringComparer.Ordinal);
                while (index < parts.Length && (parts[index].Length >= 5 ||
                    parts[index].Length == 4 && IsDigit(parts[index][0])))
                    if (!variants.Add(parts[index++])) return false;

                var extensions = new HashSet<string>(StringComparer.Ordinal);
                while (index < parts.Length && parts[index].Length == 1 && parts[index] != "x")
                {
                    if (!extensions.Add(parts[index++])) return false;
                    int start = index;
                    while (index < parts.Length && parts[index].Length >= 2) index++;
                    if (index == start) return false;
                }
            }

            if (index < parts.Length)
            {
                if (parts[index] != "x" || index == parts.Length - 1) return false;
            }

            canonical = string.Join("-", parts);
            return true;
        }

        public static IReadOnlyList<string> GetFallbackChain(string locale, string sourceLocale)
        {
            string candidate = Parse(locale);
            string source = Parse(sourceLocale);
            var chain = new List<string>();
            while (candidate.Length > 0)
            {
                chain.Add(candidate);
                int separator = candidate.LastIndexOf('-');
                if (separator < 0) break;
                candidate = candidate.Substring(0, separator);
                while (candidate.Length > 0)
                {
                    separator = candidate.LastIndexOf('-');
                    if (candidate.Length - separator != 2) break;
                    candidate = separator < 0 ? string.Empty : candidate.Substring(0, separator);
                }
            }

            if (!chain.Contains(source)) chain.Add(source);
            return chain;
        }

        private static bool IsRegion(string value) =>
            value.Length == 2 && All(value, IsLetter) || value.Length == 3 && All(value, IsDigit);

        private static bool All(string value, Func<char, bool> predicate)
        {
            foreach (char c in value)
                if (!predicate(c)) return false;
            return true;
        }

        private static bool IsLetter(char c) => c is >= 'a' and <= 'z';
        private static bool IsDigit(char c) => c is >= '0' and <= '9';
    }
}
