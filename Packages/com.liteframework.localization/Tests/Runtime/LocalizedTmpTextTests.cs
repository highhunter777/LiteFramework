#if LITEFRAMEWORK_TMP
using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Localization.Core;
using LiteFramework.Localization.Core.Contracts;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace LiteFramework.Localization.Unity.Tests
{
    /// <summary>验证 TMP 文本随语言刷新以及组件订阅的生命周期。</summary>
    public sealed class LocalizedTmpTextTests
    {
        [UnityTest]
        public IEnumerator UpdatesOnLocaleSwitchAndUnsubscribes()
        {
            var gameObject = new GameObject("本地化文本");
            try
            {
                var text = gameObject.AddComponent<TestTmpText>();
                var localized = gameObject.AddComponent<LocalizedTmpText>();
                var source = new JsonLocalizationSource((locale, _) => new ValueTask<string>(locale == "fr"
                    ? "{\"hello\":\"Bonjour\"}"
                    : "{\"hello\":\"Hello\"}"));
                var localization = new TrackingLocalization(new LocalizationService(source, "en"));

                yield return Await(localization.SetLocaleAsync("en").AsTask());
                localized.Key = "hello";
                localized.Bind(localization);
                Assert.That(text.text, Is.EqualTo("Hello"));

                yield return Await(localization.SetLocaleAsync("fr").AsTask());
                Assert.That(text.text, Is.EqualTo("Bonjour"));

                localized.Unbind();
                yield return Await(localization.SetLocaleAsync("en").AsTask());
                Assert.That(text.text, Is.EqualTo("Bonjour"));
                Assert.That(localization.SubscriberCount, Is.Zero);

                localized.Bind(localization);
                localized.Bind(localization);
                Assert.That(localization.SubscriberCount, Is.EqualTo(1));
                Object.Destroy(gameObject);
                yield return null;
                Assert.That(localization.SubscriberCount, Is.Zero);
            }
            finally
            {
                if (gameObject != null) Object.Destroy(gameObject);
            }
        }

        private static IEnumerator Await(Task task)
        {
            while (!task.IsCompleted) yield return null;
            task.GetAwaiter().GetResult();
        }

        /// <summary>保留 TMP 文本属性，隔离测试中的字体和渲染初始化。</summary>
        private sealed class TestTmpText : TextMeshPro
        {
            protected override void Awake() { }
            protected override void OnEnable() { }
            protected override void OnDisable() { }
            protected override void OnDestroy() { }
            public override void SetVerticesDirty() { }
            public override void SetLayoutDirty() { }
        }

        private sealed class TrackingLocalization : ILocalizationService
        {
            private readonly ILocalizationService _service;

            public TrackingLocalization(ILocalizationService service) => _service = service;

            public int SubscriberCount { get; private set; }
            public string CurrentLocale => _service.CurrentLocale;
            public string SourceLocale => _service.SourceLocale;
            public int MissingKeyCount => _service.MissingKeyCount;
            public event Action<string> LocaleChanged
            {
                add { SubscriberCount++; _service.LocaleChanged += value; }
                remove { SubscriberCount--; _service.LocaleChanged -= value; }
            }

            public ValueTask SetLocaleAsync(string locale, CancellationToken ct = default) => _service.SetLocaleAsync(locale, ct);
            public bool TryGet(string key, out string value) => _service.TryGet(key, out value);
            public string Get(string key) => _service.Get(key);
            public string Format(string key, params object[] args) => _service.Format(key, args);
            public string FormatRaw(string key, params object[] args) => _service.FormatRaw(key, args);
            public string FormatPlural(string key, long count, params object[] args) => _service.FormatPlural(key, count, args);
        }
    }
}
#endif
