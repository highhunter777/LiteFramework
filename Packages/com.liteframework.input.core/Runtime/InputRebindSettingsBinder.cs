using System;
using LiteFramework.Core.Settings;
using LiteFramework.Input.Core.Contracts;

namespace LiteFramework.Input.Core
{
    /// <summary>通过设置服务读写动作映射的改键覆盖。</summary>
    public sealed class InputRebindSettingsBinder
    {
        public const string DefaultKey = "input.rebinds";
        private readonly ISettingService _settings;
        private readonly IInputActionMapDriver _driver;
        private readonly ISetting<string> _setting;

        public InputRebindSettingsBinder(ISettingService settings, IInputActionMapDriver driver, string key = DefaultKey)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("设置键不能为空。", nameof(key));
            _setting = _settings.Get(key, string.Empty);
        }

        public void LoadFromSettings()
        {
            string json = _setting.Value;
            if (string.IsNullOrWhiteSpace(json)) _driver.ResetBindingOverrides();
            else _driver.LoadBindingOverridesJson(json);
        }

        public void SaveToSettings() => Save(_driver.SaveBindingOverridesJson() ?? string.Empty);

        public void Reset()
        {
            _driver.ResetBindingOverrides();
            Save(string.Empty);
        }

        private void Save(string json)
        {
            _setting.Value = json;
            _settings.SaveIfDirty();
        }
    }
}
