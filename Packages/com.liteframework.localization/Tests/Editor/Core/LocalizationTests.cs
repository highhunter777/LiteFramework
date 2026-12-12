using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Event;
using LiteFramework.Core.Logging;
using LiteFramework.Core.Settings;
using LiteFramework.Localization.Core.Contracts;
using NUnit.Framework;

namespace LiteFramework.Localization.Core.Tests
{
    /// <summary>验证语言解析、词表切换、格式化和设置桥接。</summary>
    public sealed class LocalizationTests
    {
        [TestCase("ZH-hANT-tw", "zh-Hant-TW")]
        [TestCase("ES-419", "es-419")]
        [TestCase("en-Latn-US-oxendict-u-ca-gregory-x-FOO", "en-Latn-US-oxendict-u-ca-gregory-x-foo")]
        [TestCase("I-KLINGON", "tlh")]
        [TestCase("x-GAME-a-b", "x-game-a-b")]
        public void ParsesBcp47(string input, string expected) => Assert.That(LocaleCode.Parse(input), Is.EqualTo(expected));

        [TestCase("en_US")]
        [TestCase("en--US")]
        [TestCase("en-US-Latn")]
        [TestCase("en-u")]
        [TestCase("en-u-ca-u-nu")]
        [TestCase("sl-rozaj-rozaj")]
        [TestCase("en-KR")]
        public void RejectsMalformedTags(string input) => Assert.That(LocaleCode.TryParse(input, out _), Is.False);

        [Test]
        public void LookupDropsDanglingSingletonsAndAddsSourceOnce()
        {
            Assert.That(LocaleCode.GetFallbackChain("ZH-hANT-tw", "en-US"),
                Is.EqualTo(new[] { "zh-Hant-TW", "zh-Hant", "zh", "en-US" }));
            Assert.That(LocaleCode.GetFallbackChain("en-US-u-ca-gregory-x-game", "en"),
                Is.EqualTo(new[] { "en-US-u-ca-gregory-x-game", "en-US-u-ca-gregory", "en-US-u-ca", "en-US", "en" }));
        }

        [Test]
        public void SwitchMergesSpecificToSourceAndIgnoresSameLanguage() => RunAsyncTest(async () =>
        {
            var loads = new List<string>();
            var source = new JsonLocalizationSource((locale, _) =>
            {
                loads.Add(locale);
                return new ValueTask<string>(locale switch
                {
                    "zh-Hant-TW" => "{\"specific\":\"台灣\"}",
                    "zh-Hant" => "{\"specific\":\"繁體\",\"script\":\"繁體\"}",
                    "zh" => "{\"base\":\"中文\"}",
                    _ => "{\"source\":\"English\",\"base\":\"English\"}"
                });
            });
            using var bus = new EventBus();
            var published = new List<string>();
            using var subscription = bus.Subscribe<LocaleChangedEvent>(
                (in LocaleChangedEvent change) => published.Add(change.PreviousLocale + ">" + change.CurrentLocale));
            var service = new LocalizationService(source, "EN-us", eventBus: bus);
            var changes = new List<string>();
            service.LocaleChanged += changes.Add;

            await service.SetLocaleAsync("zh-Hant-TW");
            await service.SetLocaleAsync("ZH-hANT-tw");

            Assert.That(loads, Is.EqualTo(new[] { "zh-Hant-TW", "zh-Hant", "zh", "en-US" }));
            Assert.That(changes, Is.EqualTo(new[] { "zh-Hant-TW" }));
            Assert.That(published, Is.EqualTo(new[] { ">zh-Hant-TW" }));
            Assert.That(service.Get("specific"), Is.EqualTo("台灣"));
            Assert.That(service.Get("script"), Is.EqualTo("繁體"));
            Assert.That(service.Get("base"), Is.EqualTo("中文"));
            Assert.That(service.Get("source"), Is.EqualTo("English"));
        });

        [Test]
        public void AsyncSourceFailurePreservesOldSnapshot() => RunAsyncTest(async () =>
        {
            var next = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var source = new JsonLocalizationSource((locale, _) => locale == "fr"
                ? new ValueTask<string>(next.Task)
                : new ValueTask<string>("{\"greeting\":\"Hello\"}"));
            var logger = new RecordingLogger();
            var service = new LocalizationService(source, "en", logger: logger);
            await service.SetLocaleAsync("en");
            int changes = 0;
            service.LocaleChanged += _ => changes++;

            Task switching = service.SetLocaleAsync("fr").AsTask();
            Assert.That(service.CurrentLocale, Is.EqualTo("en"));
            Assert.That(service.Get("greeting"), Is.EqualTo("Hello"));
            next.SetException(new IOException("读取失败"));
            await switching;

            Assert.That(service.CurrentLocale, Is.EqualTo("en"));
            Assert.That(service.Get("greeting"), Is.EqualTo("Hello"));
            Assert.That(changes, Is.Zero);
            Assert.That(logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(logger.Warnings[0], Does.Contain(LocalizationErrorCodes.SourceLoadFailed.Value));
        });

        [Test]
        public void CancellationAfterSourceReturnsPreventsPublish() => RunAsyncTest(async () =>
        {
            using var cancellation = new CancellationTokenSource();
            var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = new LocalizationService(new JsonLocalizationSource((_, _) => new ValueTask<string>(pending.Task)), "en");
            Task switching = service.SetLocaleAsync("fr", cancellation.Token).AsTask();

            cancellation.Cancel();
            pending.SetResult("{\"greeting\":\"Bonjour\"}");
            try { await switching; Assert.Fail("应传播取消。"); }
            catch (OperationCanceledException) { }

            Assert.That(service.CurrentLocale, Is.Empty);
        });

        [Test]
        public void FormatsParametersSafelyAndAllowsTrustedMarkup() => RunAsyncTest(async () =>
        {
            var service = CreateService(new Dictionary<string, string>
            {
                ["greeting"] = "<b>{0}</b> {1:0.00}",
                ["bad"] = "未闭合 {0"
            });
            await service.SetLocaleAsync("en");

            Assert.That(service.Format("greeting", "<i>name</i>", 1.25),
                Is.EqualTo("<b>＜i>name＜/i></b> 1.25"));
            Assert.That(service.FormatRaw("greeting", "<i>name</i>", 1.25),
                Is.EqualTo("<b><i>name</i></b> 1.25"));
            Assert.That(service.Format("bad", "内容"), Is.EqualTo("未闭合 {0"));
            Assert.That(service.Format("missing{0}", "内容"), Is.EqualTo("[missing{0}]"));
        });

        [Test]
        public void AppliesCustomPluralRuleAndFallsBackToOtherThenBase() => RunAsyncTest(async () =>
        {
            var rules = new DefaultPluralRule();
            rules.Register("fr", new ZeroRule());
            var service = CreateService(new Dictionary<string, string>
            {
                ["items.zero"] = "aucun",
                ["items.one"] = "{0} item",
                ["items.other"] = "{0} items {1}",
                ["base"] = "{0} base"
            }, rule: rules);
            await service.SetLocaleAsync("en");
            Assert.That(service.FormatPlural("items", 1), Is.EqualTo("1 item"));
            Assert.That(service.FormatPlural("items", 2, "<i>"), Is.EqualTo("2 items ＜i>"));
            Assert.That(service.FormatPlural("base", 2), Is.EqualTo("2 base"));
            await service.SetLocaleAsync("fr-CA");
            Assert.That(service.FormatPlural("items", 0), Is.EqualTo("aucun"));
        });

        [TestCase(MissingKeyBehavior.ShowKey, "[none]")]
        [TestCase(MissingKeyBehavior.Placeholder, "…")]
        [TestCase(MissingKeyBehavior.Empty, "")]
        public void MissingLookupsRecordOneWarningPerDisplayedValue(MissingKeyBehavior behavior, string expected) => RunAsyncTest(async () =>
        {
            var logger = new RecordingLogger();
            var service = CreateService(new Dictionary<string, string>(), behavior, logger: logger);
            await service.SetLocaleAsync("en");

            Assert.That(service.TryGet("none", out _), Is.False);
            Assert.That(service.MissingKeyCount, Is.Zero);
            Assert.That(service.Get("none"), Is.EqualTo(expected));
            Assert.That(service.FormatPlural("none", 1), Is.EqualTo(expected));
            Assert.That(service.MissingKeyCount, Is.EqualTo(2));
            Assert.That(logger.Warnings, Has.Count.EqualTo(2).And.All.Contains(LocalizationErrorCodes.KeyMissing.Value));
        });

        [TestCase("{\"k\":null}")]
        [TestCase("{\"k\":{}}")]
        [TestCase("{\"k\":\"v\",}")]
        [TestCase("{\"k\":\"v\",\"k\":\"w\"}")]
        [TestCase("{}[]")]
        [TestCase("{\"k\":\"\\u00 0\"}")]
        public void RejectsInvalidFlatJson(string json) =>
            Assert.That(() => JsonLocalizationSource.Parse(json), Throws.TypeOf<FormatException>());

        [Test]
        public void ReadsJsonEscapesAndUnicode()
        {
            var table = JsonLocalizationSource.Parse("\uFEFF {\"a\\u0062\":\"引号\\\"和\\n\\uD83D\\uDE03\",\"empty\":\"\"}");
            Assert.That(table["ab"], Is.EqualTo("引号\"和\n😃"));
            Assert.That(table["empty"], Is.Empty);
        }

        [Test]
        public void BinderRestoresRecordsSavesAndUnsubscribes() => RunAsyncTest(async () =>
        {
            var settings = new TestSettings();
            var service = CreateService(new Dictionary<string, string>());
            settings.Locale.Value = "FR-ca";
            using (var binder = new LocalizationSettingsBinder(service, settings))
            {
                await binder.RestoreAsync();
                Assert.That(service.CurrentLocale, Is.EqualTo("fr-CA"));
                Assert.That(settings.Locale.Value, Is.EqualTo("fr-CA"));
                await service.SetLocaleAsync("en");
                await binder.SaveAsync();
                Assert.That(settings.SavedLocale, Is.EqualTo("en"));
            }
            await service.SetLocaleAsync("ja");
            Assert.That(settings.Locale.Value, Is.EqualTo("en"));
        });

        private static void RunAsyncTest(Func<Task> run) => Task.Run(run).GetAwaiter().GetResult();

        private static LocalizationService CreateService(IReadOnlyDictionary<string, string> table,
            MissingKeyBehavior behavior = MissingKeyBehavior.ShowKey, IPluralRule rule = null, ILogger logger = null)
        {
            var source = new MemoryLocalizationSource(new Dictionary<string, IReadOnlyDictionary<string, string>>
            {
                ["en"] = table
            });
            return new LocalizationService(source, "en", behavior, rule, logger);
        }

        private sealed class ZeroRule : IPluralRule
        {
            public PluralCategory Select(string locale, long count) =>
                count == 0 ? PluralCategory.Zero : PluralCategory.Other;
        }

        private sealed class RecordingLogger : ILogger
        {
            public List<string> Warnings { get; } = new();
            public bool IsEnabled(LogLevel level) => level == LogLevel.Warning;
            public void Write(LogLevel level, string message, Exception exception = null)
            {
                if (IsEnabled(level)) Warnings.Add(message);
            }
        }

        private sealed class TestSettings : ISettingService
        {
            public ISetting<string> Locale { get; } = new TestSetting();
            public string SavedLocale { get; private set; }
            public bool IsDirty => Locale.Value != SavedLocale;
            public ISetting<T> Get<T>(string key, T defaultValue = default)
            {
                Assert.That(key, Is.EqualTo(Locale.Key));
                return (ISetting<T>)Locale;
            }

            public void Load() => Locale.Value = SavedLocale;
            public Task LoadAsync(CancellationToken ct = default) { Load(); return Task.CompletedTask; }
            public void Save() => SavedLocale = Locale.Value;
            public Task SaveAsync(CancellationToken ct = default) { Save(); return Task.CompletedTask; }
            public void SaveIfDirty() { if (IsDirty) Save(); }
            public Task SaveIfDirtyAsync(CancellationToken ct = default) { SaveIfDirty(); return Task.CompletedTask; }
        }

        private sealed class TestSetting : ISetting<string>
        {
            public string Key => "localization.locale";
            private string _value;
            public string Value
            {
                get => _value;
                set { _value = value; Changed?.Invoke(value); }
            }
            public event Action<string> Changed;
        }
    }
}
