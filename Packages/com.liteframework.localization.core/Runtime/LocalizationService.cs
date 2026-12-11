using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Event;
using LiteFramework.Core.Logging;
using LiteFramework.Localization.Core.Contracts;

namespace LiteFramework.Localization.Core
{
    /// <summary>串行加载词表，并以快照原子发布语言与词条。</summary>
    public sealed class LocalizationService : ILocalizationService
    {
        private readonly ILocalizationSource _source;
        private readonly string _sourceLocale;
        private readonly MissingKeyBehavior _missingKeyBehavior;
        private readonly IPluralRule _pluralRule;
        private readonly ILogger _logger;
        private readonly IEventBus _eventBus;
        private readonly SemaphoreSlim _switchGate = new(1, 1);
        private Snapshot _snapshot = new(string.Empty, MemoryLocalizationSource.Empty);
        private int _missingKeyCount;

        public LocalizationService(ILocalizationSource source, string sourceLocale,
            MissingKeyBehavior missingKeyBehavior = MissingKeyBehavior.ShowKey,
            IPluralRule pluralRule = null, ILogger logger = null, IEventBus eventBus = null)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _sourceLocale = LocaleCode.Parse(sourceLocale);
            if (!Enum.IsDefined(typeof(MissingKeyBehavior), missingKeyBehavior))
                throw new ArgumentOutOfRangeException(nameof(missingKeyBehavior));
            _missingKeyBehavior = missingKeyBehavior;
            _pluralRule = pluralRule ?? new DefaultPluralRule();
            _logger = logger;
            _eventBus = eventBus;
        }

        public string CurrentLocale => Volatile.Read(ref _snapshot).Locale;
        public string SourceLocale => _sourceLocale;
        public int MissingKeyCount => Volatile.Read(ref _missingKeyCount);
        public event Action<string> LocaleChanged;

        public async ValueTask SetLocaleAsync(string locale, CancellationToken ct = default)
        {
            string canonical = LocaleCode.Parse(locale);
            await _switchGate.WaitAsync(ct);
            try
            {
                string previous = CurrentLocale;
                if (canonical == previous) return;

                var entries = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (string candidate in LocaleCode.GetFallbackChain(canonical, SourceLocale))
                {
                    ct.ThrowIfCancellationRequested();
                    IReadOnlyDictionary<string, string> table;
                    try
                    {
                        table = await _source.LoadAsync(candidate, ct);
                    }
                    catch (Exception error) when (error is LiteException or IOException or
                        FormatException or UnauthorizedAccessException)
                    {
                        ct.ThrowIfCancellationRequested();
                        _logger?.Write(LogLevel.Warning,
                            $"[{LocalizationErrorCodes.SourceLoadFailed}] 无法加载语言“{candidate}”的词表。", error);
                        return;
                    }

                    foreach (var entry in table)
                        if (entry.Value != null) entries.TryAdd(entry.Key, entry.Value);
                }

                ct.ThrowIfCancellationRequested();
                Volatile.Write(ref _snapshot, new Snapshot(canonical, entries));
                LocaleChanged?.Invoke(canonical);
                _eventBus?.Publish(new LocaleChangedEvent(previous, canonical));
            }
            finally
            {
                _switchGate.Release();
            }
        }

        public bool TryGet(string key, out string value)
        {
            ValidateKey(key);
            return Volatile.Read(ref _snapshot).Entries.TryGetValue(key, out value);
        }

        public string Get(string key) => TryGet(key, out string value) ? value : ReportMissing(key);

        public string Format(string key, params object[] args) => FormatKey(key, args, escape: true);

        public string FormatRaw(string key, params object[] args) => FormatKey(key, args, escape: false);

        public string FormatPlural(string key, long count, params object[] args)
        {
            ValidateKey(key);
            if (args == null) throw new ArgumentNullException(nameof(args));
            Snapshot snapshot = Volatile.Read(ref _snapshot);
            string locale = snapshot.Locale.Length == 0 ? SourceLocale : snapshot.Locale;
            PluralCategory category = _pluralRule.Select(locale, count);
            string categoryKey = key + "." + category.ToString().ToLowerInvariant();
            if (!snapshot.Entries.TryGetValue(categoryKey, out string template) &&
                !snapshot.Entries.TryGetValue(key + ".other", out template) &&
                !snapshot.Entries.TryGetValue(key, out template)) return ReportMissing(key);

            var pluralArgs = new object[args.Length + 1];
            pluralArgs[0] = count;
            Array.Copy(args, 0, pluralArgs, 1, args.Length);
            return Interpolate(template, pluralArgs, escape: true);
        }

        private string ReportMissing(string key)
        {
            Interlocked.Increment(ref _missingKeyCount);
            _logger?.Write(LogLevel.Warning, $"[{LocalizationErrorCodes.KeyMissing}] 缺少词条“{key}”。");
            return _missingKeyBehavior switch
            {
                MissingKeyBehavior.Placeholder => "…",
                MissingKeyBehavior.Empty => string.Empty,
                _ => "[" + key + "]"
            };
        }

        private string FormatKey(string key, object[] args, bool escape)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            return TryGet(key, out string template) ? Interpolate(template, args, escape) : ReportMissing(key);
        }

        private string Interpolate(string template, object[] args, bool escape)
        {
            try
            {
                IFormatProvider formatter = escape ? SafeFormatter.Instance : CultureInfo.InvariantCulture;
                return string.Format(formatter, template, args);
            }
            catch (FormatException error)
            {
                _logger?.Write(LogLevel.Warning, $"词条格式无效：{template}", error);
                return template;
            }
        }

        private static void ValidateKey(string key)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("词条键不能为空。", nameof(key));
        }

        /// <summary>保存同一次发布的语言与词表。</summary>
        private sealed class Snapshot
        {
            public Snapshot(string locale, IReadOnlyDictionary<string, string> entries)
            {
                Locale = locale;
                Entries = entries;
            }

            public string Locale { get; }
            public IReadOnlyDictionary<string, string> Entries { get; }
        }

        /// <summary>在格式化参数后转义富文本标签的起始字符。</summary>
        private sealed class SafeFormatter : IFormatProvider, ICustomFormatter
        {
            public static readonly SafeFormatter Instance = new();

            public object GetFormat(Type formatType) => formatType == typeof(ICustomFormatter) ? this : null;

            public string Format(string format, object arg, IFormatProvider formatProvider)
            {
                string value = arg is IFormattable formattable
                    ? formattable.ToString(format, CultureInfo.InvariantCulture)
                    : arg?.ToString();
                return (value ?? string.Empty).Replace('<', '＜');
            }
        }
    }
}
