using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Logging;
using LiteFramework.Core.Settings;

namespace LiteFramework.Audio.Core
{
    /// <summary>双向同步总线设置，并通过设置服务保存音量和静音状态。</summary>
    public sealed class AudioSettingsBinder : IDisposable
    {
        private readonly AudioService _audio;
        private readonly ISettingService _settings;
        private readonly ILogger _logger;
        private readonly Binding[] _bindings = new Binding[AudioValues.Buses.Length];
        private bool _disposed;

        public AudioSettingsBinder(AudioService audio, ISettingService settings, ILogger logger = null)
        {
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _logger = logger;

            try
            {
                foreach (AudioBus bus in AudioValues.Buses)
                {
                    string prefix = "audio." + bus.ToString().ToLower(CultureInfo.InvariantCulture);
                    var binding = new Binding(_settings.Get(prefix + ".volume", 1f),
                        _settings.Get(prefix + ".muted", false),
                        value => ApplyVolume(bus, value), value => _audio.SetBusMuted(bus, value));
                    _bindings[(int)bus] = binding;
                    binding.ApplyVolume(binding.Volume.Value);
                    binding.ApplyMute(binding.Muted.Value);
                    binding.Volume.Changed += binding.ApplyVolume;
                    binding.Muted.Changed += binding.ApplyMute;
                }
                _audio.VolumeChanged += WriteVolume;
                _audio.MuteChanged += WriteMute;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Save()
        {
            ThrowIfDisposed();
            _settings.SaveIfDirty();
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
            _audio.VolumeChanged -= WriteVolume;
            _audio.MuteChanged -= WriteMute;
            foreach (Binding binding in _bindings)
            {
                if (binding == null) continue;
                binding.Volume.Changed -= binding.ApplyVolume;
                binding.Muted.Changed -= binding.ApplyMute;
            }
        }

        private void ApplyVolume(AudioBus bus, float value)
        {
            if (!(value >= 0f && value <= 1f))
            {
                _logger?.Write(LogLevel.Warning, $"总线 {bus} 的音量设置无效，使用默认值。");
                value = 1f;
            }
            _audio.SetBusVolume(bus, value);
        }

        private void WriteVolume(AudioBus bus) => _bindings[(int)bus].Volume.Value = _audio.GetBusVolume(bus);
        private void WriteMute(AudioBus bus) => _bindings[(int)bus].Muted.Value = _audio.IsBusMuted(bus);

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AudioSettingsBinder));
        }

        private sealed class Binding
        {
            internal Binding(ISetting<float> volume, ISetting<bool> muted, Action<float> applyVolume, Action<bool> applyMute)
            {
                Volume = volume;
                Muted = muted;
                ApplyVolume = applyVolume;
                ApplyMute = applyMute;
            }

            internal readonly ISetting<float> Volume;
            internal readonly ISetting<bool> Muted;
            internal readonly Action<float> ApplyVolume;
            internal readonly Action<bool> ApplyMute;
        }
    }
}
