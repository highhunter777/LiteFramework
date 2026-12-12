namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>定义单次播放的音量、音高、淡入和空间参数。</summary>
    public readonly struct AudioPlayOptions
    {
        private readonly float? _volumeScale;

        public AudioPlayOptions(float volumeScale = 1f, float? pitchOverride = null, float fadeInSeconds = 0f,
            float spatialBlend = 0f, AudioPosition position = default, string voiceKey = null)
        {
            _volumeScale = AudioValues.NonNegative(volumeScale, nameof(volumeScale));
            if (pitchOverride.HasValue) AudioValues.Finite(pitchOverride.Value, nameof(pitchOverride));
            PitchOverride = pitchOverride;
            FadeInSeconds = AudioValues.NonNegative(fadeInSeconds, nameof(fadeInSeconds));
            SpatialBlend = AudioValues.Unit(spatialBlend, nameof(spatialBlend));
            Position = position;
            VoiceKey = voiceKey;
        }

        public float VolumeScale => _volumeScale ?? 1f;
        public float? PitchOverride { get; }
        public float FadeInSeconds { get; }
        public float SpatialBlend { get; }
        public AudioPosition Position { get; }
        public string VoiceKey { get; }
    }
}
