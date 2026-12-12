using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Settings;
using LiteFramework.Localization.Core.Contracts;

namespace LiteFramework.Localization.Core
{
    /// <summary>从设置恢复语言并记录成功的切换，供设置服务持久化。</summary>
    public sealed class LocalizationSettingsBinder : IDisposable
    {
        public const string DefaultKey = "localization.locale";

        private readonly ILocalizationService _localization;
        private readonly ISettingService _settings;
        private readonly ISetting<string> _locale;
        private bool _disposed;

        public LocalizationSettingsBinder(ILocalizationService localization, ISettingService settings,
            string key = DefaultKey)
        {
            _localization = localization ?? throw new ArgumentNullException(nameof(localization));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _locale = settings.Get(key, localization.SourceLocale);
            _localization.LocaleChanged += RecordLocale;
        }

        public async ValueTask RestoreAsync(CancellationToken ct = default)
        {
            ThrowIfDisposed();
            string target = LocaleCode.TryParse(_locale.Value, out string stored) ? stored : _localization.SourceLocale;
            await _localization.SetLocaleAsync(target, ct);
            ThrowIfDisposed();
            if (_localization.CurrentLocale == target) RecordLocale(target);
        }

        public Task SaveAsync(CancellationToken ct = default)
        {
            ThrowIfDisposed();
            return _settings.SaveIfDirtyAsync(ct);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _localization.LocaleChanged -= RecordLocale;
        }

        private void RecordLocale(string locale) => _locale.Value = locale;

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(LocalizationSettingsBinder));
        }
    }
}
