using LiteFramework.Core.Asset;

using System;

namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>声明音效资源、总线与播放调度规则。</summary>
    public sealed class AudioCueDescriptor
    {
        public AudioCueDescriptor(string cueId, AssetKey assetKey, AudioBus bus, float volume = 1f,
            float pitchMin = 1f, float pitchMax = 1f, bool loop = false, int priority = 0,
            float cooldownSeconds = 0f, int maxConcurrent = 0)
        {
            CueId = AudioValues.Required(cueId, nameof(cueId));
            if (!assetKey.IsValid) throw new ArgumentException("资源地址不能为空。", nameof(assetKey));
            AssetKey = assetKey;
            AudioValues.Bus(bus, nameof(bus));
            if (bus == AudioBus.Master) throw new ArgumentOutOfRangeException(nameof(bus), "主总线不能直接播放音效。");
            Bus = bus;
            Volume = AudioValues.Unit(volume, nameof(volume));
            PitchMin = AudioValues.Finite(pitchMin, nameof(pitchMin));
            PitchMax = AudioValues.Finite(pitchMax, nameof(pitchMax));
            if (pitchMin > pitchMax) throw new ArgumentOutOfRangeException(nameof(pitchMax));
            Loop = loop;
            Priority = priority;
            CooldownSeconds = AudioValues.NonNegative(cooldownSeconds, nameof(cooldownSeconds));
            if (maxConcurrent < 0) throw new ArgumentOutOfRangeException(nameof(maxConcurrent));
            MaxConcurrent = maxConcurrent;
        }

        public string CueId { get; }
        public AssetKey AssetKey { get; }
        public AudioBus Bus { get; }
        public float Volume { get; }
        public float PitchMin { get; }
        public float PitchMax { get; }
        public bool Loop { get; }
        public int Priority { get; }
        public float CooldownSeconds { get; }
        public int MaxConcurrent { get; }
    }
}
