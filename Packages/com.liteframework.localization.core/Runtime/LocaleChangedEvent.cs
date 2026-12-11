namespace LiteFramework.Localization.Core
{
    /// <summary>携带已发布的语言切换；首次加载时旧语言为空。</summary>
    public readonly struct LocaleChangedEvent
    {
        public LocaleChangedEvent(string previousLocale, string currentLocale)
        {
            PreviousLocale = previousLocale;
            CurrentLocale = currentLocale;
        }

        public string PreviousLocale { get; }
        public string CurrentLocale { get; }
    }
}
