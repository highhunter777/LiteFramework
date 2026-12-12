#if LITEFRAMEWORK_TMP
using System;
using LiteFramework.Localization.Core.Contracts;
using TMPro;
using UnityEngine;

namespace LiteFramework.Localization.Unity
{
    /// <summary>按词条键绑定 TMP 文本，并在语言切换时刷新。</summary>
    [DisallowMultipleComponent]
    public sealed class LocalizedTmpText : MonoBehaviour
    {
        [SerializeField] private string _key;
        private TMP_Text _text;
        private ILocalizationService _localization;

        public string Key
        {
            get => _key;
            set
            {
                _key = value;
                Refresh();
            }
        }

        public void Bind(ILocalizationService localization)
        {
            if (localization == null) throw new ArgumentNullException(nameof(localization));
            if (!TryGetComponent(out _text))
                throw new InvalidOperationException("LocalizedTmpText 必须与 TMP 文本组件放在同一个对象上。");
            Unbind();
            _localization = localization;
            _localization.LocaleChanged += OnLocaleChanged;
            Refresh();
        }

        public void Unbind()
        {
            if (_localization == null) return;
            _localization.LocaleChanged -= OnLocaleChanged;
            _localization = null;
        }

        private void OnLocaleChanged(string locale) => Refresh();

        private void Refresh()
        {
            if (_localization != null && _text != null)
                _text.text = string.IsNullOrEmpty(_key) ? string.Empty : _localization.Get(_key);
        }

        private void OnDestroy() => Unbind();
    }
}
#endif
