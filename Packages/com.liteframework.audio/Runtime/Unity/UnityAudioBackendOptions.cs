using System;
using System.Collections.Generic;
using LiteFramework.Audio.Core.Contracts;
using UnityEngine.Audio;

namespace LiteFramework.Audio.Unity
{
    /// <summary>配置各播放总线的声道容量及可选混音组。</summary>
    public sealed class UnityAudioBackendOptions
    {
        public int BgmVoices { get; set; } = 2;
        public int SfxVoices { get; set; } = 8;
        public int UiVoices { get; set; } = 4;
        public int VoiceVoices { get; set; } = 2;
        public Dictionary<AudioBus, AudioMixerGroup> MixerGroups { get; } = new();

        internal int GetCapacity(AudioBus bus)
        {
            int capacity = bus switch
            {
                AudioBus.Bgm => BgmVoices,
                AudioBus.Sfx => SfxVoices,
                AudioBus.Ui => UiVoices,
                AudioBus.Voice => VoiceVoices,
                _ => throw new ArgumentOutOfRangeException(nameof(bus))
            };
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity), $"总线 {bus} 的声道数量不能为负数。");
            return capacity;
        }
    }
}
