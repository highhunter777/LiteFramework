using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Audio.Core.Contracts;
using UnityEngine;

namespace LiteFramework.Audio.Unity
{
    /// <summary>控制可复用音源，并以非缩放时间更新独立的淡变系数。</summary>
    public sealed class UnityAudioVoice : IAudioVoice
    {
        private readonly AudioSource _source;
        private float _volume;
        private long _revision;

        public UnityAudioVoice(AudioSource source)
        {
            _source = source != null ? source : throw new ArgumentNullException(nameof(source));
        }

        public bool IsPlaying => _source != null && _source.isPlaying;
        public float FadeScale { get; private set; } = 1f;

        public void ConfigureAndPlay(object clip, AudioCueDescriptor cue, AudioPlayOptions options,
            float pitch, float effectiveVolume, float initialScale)
        {
            if (clip is not AudioClip audioClip || audioClip == null) throw new ArgumentException("音频资源类型无效。", nameof(clip));
            if (cue == null) throw new ArgumentNullException(nameof(cue));

            Stop();
            _source.clip = audioClip;
            _source.playOnAwake = false;
            _source.loop = cue.Loop;
            _source.pitch = pitch;
            _source.mute = false;
            _source.panStereo = 0f;
            _source.spatialBlend = options.SpatialBlend;
            _source.spatialize = false;
            _source.spatializePostEffects = false;
            _source.dopplerLevel = 1f;
            _source.spread = 0f;
            _source.reverbZoneMix = 1f;
            _source.rolloffMode = AudioRolloffMode.Logarithmic;
            _source.minDistance = 1f;
            _source.maxDistance = 500f;
            _source.transform.localPosition = Vector3.zero;
            if (options.SpatialBlend > 0f)
                _source.transform.position = new Vector3(options.Position.X, options.Position.Y, options.Position.Z);

            FadeScale = initialScale;
            SetEffectiveVolume(effectiveVolume);
            _source.Play();
        }

        public void SetEffectiveVolume(float volume)
        {
            _volume = volume;
            ApplyVolume();
        }

        public void Stop()
        {
            _revision++;
            FadeScale = 1f;
            _volume = 0f;
            if (_source == null) return;
            _source.Stop();
            _source.clip = null;
            ApplyVolume();
        }

        public async ValueTask FadeVolumeAsync(float fromScale, float toScale, float durationSeconds, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            long revision = ++_revision;
            FadeScale = fromScale;
            ApplyVolume();

            float elapsed = 0f;
            while (elapsed < durationSeconds)
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                if (revision != _revision || !IsPlaying) return;
                elapsed += Time.unscaledDeltaTime;
                FadeScale = Mathf.Lerp(fromScale, toScale, elapsed / durationSeconds);
                ApplyVolume();
            }

            if (toScale == 0f) Stop();
            else
            {
                FadeScale = toScale;
                ApplyVolume();
            }
        }

        private void ApplyVolume()
        {
            if (_source != null) _source.volume = _volume * FadeScale;
        }
    }
}
