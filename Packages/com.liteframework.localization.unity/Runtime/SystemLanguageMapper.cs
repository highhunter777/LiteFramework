using LiteFramework.Localization.Core;
using UnityEngine;

namespace LiteFramework.Localization.Unity
{
    /// <summary>将 Unity 系统语言转换为本地化服务使用的 BCP-47 标签。</summary>
    public static class SystemLanguageMapper
    {
        public static string Map(SystemLanguage language, string fallbackLocale = "en-US") => language switch
        {
            SystemLanguage.Afrikaans => "af",
            SystemLanguage.Arabic => "ar",
            SystemLanguage.Basque => "eu",
            SystemLanguage.Belarusian => "be",
            SystemLanguage.Bulgarian => "bg",
            SystemLanguage.Catalan => "ca",
            SystemLanguage.Chinese => "zh",
            SystemLanguage.ChineseSimplified => "zh-CN",
            SystemLanguage.ChineseTraditional => "zh-TW",
            SystemLanguage.Czech => "cs",
            SystemLanguage.Danish => "da",
            SystemLanguage.Dutch => "nl",
            SystemLanguage.English => "en-US",
            SystemLanguage.Estonian => "et",
            SystemLanguage.Faroese => "fo",
            SystemLanguage.Finnish => "fi",
            SystemLanguage.French => "fr",
            SystemLanguage.German => "de",
            SystemLanguage.Greek => "el",
            SystemLanguage.Hebrew => "he",
            SystemLanguage.Hungarian => "hu",
            SystemLanguage.Icelandic => "is",
            SystemLanguage.Indonesian => "id",
            SystemLanguage.Italian => "it",
            SystemLanguage.Japanese => "ja-JP",
            SystemLanguage.Korean => "ko-KR",
            SystemLanguage.Latvian => "lv",
            SystemLanguage.Lithuanian => "lt",
            SystemLanguage.Norwegian => "no",
            SystemLanguage.Polish => "pl",
            SystemLanguage.Portuguese => "pt",
            SystemLanguage.Romanian => "ro",
            SystemLanguage.Russian => "ru",
            SystemLanguage.SerboCroatian => "sh",
            SystemLanguage.Slovak => "sk",
            SystemLanguage.Slovenian => "sl",
            SystemLanguage.Spanish => "es",
            SystemLanguage.Swedish => "sv",
            SystemLanguage.Thai => "th",
            SystemLanguage.Turkish => "tr",
            SystemLanguage.Ukrainian => "uk",
            SystemLanguage.Vietnamese => "vi",
            _ => LocaleCode.Parse(fallbackLocale)
        };
    }
}
