using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Logging;

namespace LiteFramework.Audio.Core
{
    /// <summary>在固定声道池中调度播放，并维护总线混音和背景音乐切换。</summary>
    public sealed class AudioService : IAudioService
    {
        private static long _nextHandle;
        private readonly object _gate = new();
        private readonly IAudioCueRegistry _registry;
        private readonly IAudioBackend _backend;
        private readonly ITimeProvider _time;
        private readonly Func<double> _random;
        private readonly ILogger _logger;
        private readonly BusState[] _buses = new BusState[AudioValues.Buses.Length];
        private readonly Dictionary<string, long> _lastStarted = new(StringComparer.Ordinal);
        private readonly Dictionary<int, Slot> _active = new();
        private long _bgmRequest;
        private bool _disposed;

        public AudioService(IAudioCueRegistry registry, IAudioBackend backend, ITimeProvider time,
            ILogger logger = null, Func<double> random = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _time = time ?? throw new ArgumentNullException(nameof(time));
            _logger = logger;
            _random = random ?? new Random().NextDouble;

            foreach (AudioBus bus in AudioValues.Buses)
            {
                IReadOnlyList<IAudioVoice> voices = bus == AudioBus.Master
                    ? Array.Empty<IAudioVoice>()
                    : backend.GetVoices(bus);
                _buses[(int)bus] = new BusState(voices);
            }
        }

        internal event Action<AudioBus> VolumeChanged;
        internal event Action<AudioBus> MuteChanged;

        public ValueTask<AudioHandle> PlayAsync(string cueId, AudioPlayOptions options = default, CancellationToken ct = default) =>
            PlayCoreAsync(cueId, options, switchBgm: false, ct);

        public ValueTask<AudioHandle> PlayBgmAsync(string cueId, float crossfadeSeconds = 0.5f, CancellationToken ct = default) =>
            PlayCoreAsync(cueId, new AudioPlayOptions(fadeInSeconds: crossfadeSeconds), switchBgm: true, ct);

        private async ValueTask<AudioHandle> PlayCoreAsync(string cueId, AudioPlayOptions options, bool switchBgm, CancellationToken ct)
        {
            AudioCueDescriptor cue;
            BusState bus;
            long generation;
            long bgmRequest = 0;
            lock (_gate)
            {
                ThrowIfDisposed();
                ct.ThrowIfCancellationRequested();
                if (!_registry.TryGet(AudioValues.Required(cueId, nameof(cueId)), out cue))
                    return Warn(AudioErrorCodes.CueNotRegistered, $"音效未注册：{cueId}。");
                if (switchBgm && cue.Bus != AudioBus.Bgm) throw new ArgumentException("音效必须属于背景音乐总线。", nameof(cueId));

                bus = _buses[(int)cue.Bus];
                generation = bus.Generation;
                if (switchBgm)
                {
                    bgmRequest = ++_bgmRequest;
                    AudioHandle current = FindBgm(bus, cueId);
                    if (current.IsValid) return current;
                }

                if (SelectSlot(bus, cue, options, switchBgm) == null) return default;
            }

            object clip;
            try
            {
                clip = await _backend.LoadClipAsync(cue.AssetAddress, ct);
            }
            catch (LiteException error) when (error.Code == AssetErrorCodes.NotFound || error.Code == AudioErrorCodes.InvalidClip)
            {
                lock (_gate) ThrowIfDisposed();
                ct.ThrowIfCancellationRequested();
                return Warn(AudioErrorCodes.InvalidClip, $"音频资源不可用：{cue.AssetAddress}。", error);
            }

            lock (_gate)
            {
                ThrowIfDisposed();
                ct.ThrowIfCancellationRequested();
                if (generation != bus.Generation) return default;
                if (switchBgm)
                {
                    AudioHandle current = FindBgm(bus, cueId);
                    if (current.IsValid) return current;
                    if (bgmRequest != _bgmRequest) return default;
                }

                if (clip == null) return Warn(AudioErrorCodes.InvalidClip, $"音频资源为空：{cue.AssetAddress}。");

                Slot slot = SelectSlot(bus, cue, options, switchBgm);
                if (slot == null) return default;

                float pitch = options.PitchOverride ?? SelectPitch(cue);
                var playback = new Playback(new AudioHandle(checked((int)Interlocked.Increment(ref _nextHandle))), cue, options);
                End(slot);
                float initialScale = options.FadeInSeconds > 0f ? 0f : 1f;
                try
                {
                    slot.Voice.ConfigureAndPlay(clip, cue, options, pitch, EffectiveVolume(playback), initialScale);
                }
                catch
                {
                    slot.Voice.Stop();
                    throw;
                }

                slot.Playback = playback;
                _active.Add(playback.Handle.Id, slot);
                bus.Next = (slot.Index + 1) % bus.Slots.Length;
                if (cue.CooldownSeconds > 0f) _lastStarted[cue.CueId] = _time.GetTimestamp();

                if (switchBgm)
                {
                    foreach (Slot previous in bus.Slots)
                        if (previous != slot && previous.Playback != null)
                            StopSlot(previous, options.FadeInSeconds);
                }

                if (initialScale == 0f) BeginFade(slot, 1f, options.FadeInSeconds);
                return playback.Handle;
            }
        }

        public void Stop(AudioHandle handle, float fadeOutSeconds = 0f)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                AudioValues.NonNegative(fadeOutSeconds, nameof(fadeOutSeconds));
                if (_active.TryGetValue(handle.Id, out Slot slot)) StopSlot(slot, fadeOutSeconds);
            }
        }

        public void StopBus(AudioBus bus, float fadeOutSeconds = 0f)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                int index = AudioValues.Bus(bus, nameof(bus));
                AudioValues.NonNegative(fadeOutSeconds, nameof(fadeOutSeconds));
                if (bus == AudioBus.Master)
                {
                    foreach (BusState state in _buses) StopBus(state, fadeOutSeconds);
                }
                else StopBus(_buses[index], fadeOutSeconds);
            }
        }

        public void StopAll() => StopBus(AudioBus.Master);

        public void SetBusVolume(AudioBus bus, float volume)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                BusState state = _buses[AudioValues.Bus(bus, nameof(bus))];
                AudioValues.Unit(volume, nameof(volume));
                if (state.Volume == volume) return;
                state.Volume = volume;
                RefreshVolumes(bus);
            }
            VolumeChanged?.Invoke(bus);
        }

        public float GetBusVolume(AudioBus bus)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                return _buses[AudioValues.Bus(bus, nameof(bus))].Volume;
            }
        }

        public void SetBusMuted(AudioBus bus, bool muted)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                BusState state = _buses[AudioValues.Bus(bus, nameof(bus))];
                if (state.Muted == muted) return;
                state.Muted = muted;
                RefreshVolumes(bus);
            }
            MuteChanged?.Invoke(bus);
        }

        public bool IsBusMuted(AudioBus bus)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                return _buses[AudioValues.Bus(bus, nameof(bus))].Muted;
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                VolumeChanged = null;
                MuteChanged = null;
                foreach (BusState bus in _buses) StopBus(bus, 0f);
                _lastStarted.Clear();
                _backend.ReleaseClipCache();
            }
        }

        private Slot SelectSlot(BusState bus, AudioCueDescriptor cue, AudioPlayOptions options, bool switchBgm)
        {
            ReclaimFinishedVoices();
            if (cue.CooldownSeconds > 0f && _lastStarted.TryGetValue(cue.CueId, out long last) &&
                _time.GetElapsedTime(last).TotalSeconds < cue.CooldownSeconds)
                return null;

            Slot retrigger = null;
            if (!string.IsNullOrEmpty(options.VoiceKey))
            {
                foreach (Slot slot in bus.Slots)
                {
                    if (slot.Playback?.Options.VoiceKey == options.VoiceKey)
                    {
                        retrigger = slot;
                        break;
                    }
                }
            }

            if (cue.MaxConcurrent > 0)
            {
                int concurrent = 0;
                foreach (Slot slot in _active.Values)
                {
                    if (slot != retrigger && slot.Playback.Cue.CueId == cue.CueId && ++concurrent >= cue.MaxConcurrent)
                        return null;
                }
            }
            if (retrigger != null) return retrigger;

            Slot candidate = null;
            for (int offset = 0; offset < bus.Slots.Length; offset++)
            {
                Slot slot = bus.Slots[(bus.Next + offset) % bus.Slots.Length];
                if (slot.Playback == null) return slot;
                if (switchBgm ? PreferBgmReplacement(slot, candidate) :
                    slot.Playback.Cue.Priority < cue.Priority && PreferPriorityReplacement(slot, candidate))
                    candidate = slot;
            }
            return candidate;
        }

        private static bool PreferPriorityReplacement(Slot slot, Slot candidate) =>
            candidate == null || slot.Playback.Cue.Priority < candidate.Playback.Cue.Priority ||
            (slot.Playback.Cue.Priority == candidate.Playback.Cue.Priority &&
                slot.Playback.Handle.Id < candidate.Playback.Handle.Id);

        private static bool PreferBgmReplacement(Slot slot, Slot candidate) =>
            candidate == null || (slot.Playback.FadingOut && !candidate.Playback.FadingOut) ||
            (slot.Playback.FadingOut == candidate.Playback.FadingOut && slot.Playback.Handle.Id < candidate.Playback.Handle.Id);

        private static AudioHandle FindBgm(BusState bus, string cueId)
        {
            foreach (Slot slot in bus.Slots)
            {
                Playback item = slot.Playback;
                if (item != null && !item.FadingOut && item.Cue.CueId == cueId && slot.Voice.IsPlaying)
                    return item.Handle;
            }
            return default;
        }

        private void ReclaimFinishedVoices()
        {
            foreach (BusState bus in _buses)
                foreach (Slot slot in bus.Slots)
                    if (slot.Playback != null && !slot.Voice.IsPlaying) End(slot);
        }

        private float SelectPitch(AudioCueDescriptor cue)
        {
            if (cue.PitchMin == cue.PitchMax) return cue.PitchMin;
            double sample = _random();
            if (!(sample >= 0d && sample <= 1d))
                throw new InvalidOperationException("随机源必须返回介于零和一之间的数值。");
            return (float)(cue.PitchMin + ((double)cue.PitchMax - cue.PitchMin) * sample);
        }

        private float EffectiveVolume(Playback item)
        {
            BusState master = _buses[(int)AudioBus.Master];
            BusState bus = _buses[(int)item.Cue.Bus];
            if (master.Muted || bus.Muted) return 0f;
            return Math.Min(1f, master.Volume * bus.Volume * item.Cue.Volume * item.Options.VolumeScale);
        }

        private void RefreshVolumes(AudioBus bus)
        {
            foreach (Slot slot in _active.Values)
                if (bus == AudioBus.Master || slot.Playback.Cue.Bus == bus)
                    slot.Voice.SetEffectiveVolume(EffectiveVolume(slot.Playback));
        }

        private void StopBus(BusState bus, float duration)
        {
            bus.Generation++;
            foreach (Slot slot in bus.Slots) StopSlot(slot, duration);
        }

        private void StopSlot(Slot slot, float duration)
        {
            Playback playback = slot.Playback;
            if (playback == null) return;
            if (duration <= 0f || !slot.Voice.IsPlaying) End(slot);
            else if (!playback.FadingOut)
            {
                playback.FadingOut = true;
                BeginFade(slot, 0f, duration);
            }
        }

        private void End(Slot slot)
        {
            Playback playback = slot.Playback;
            if (playback == null) return;
            slot.Playback = null;
            _active.Remove(playback.Handle.Id);
            CancelFade(playback);
            slot.Voice.Stop();
        }

        private void BeginFade(Slot slot, float target, float duration)
        {
            Playback playback = slot.Playback;
            CancelFade(playback);
            var fade = new CancellationTokenSource();
            playback.Fade = fade;
            _ = ObserveFadeAsync(slot, playback, fade, target, duration);
        }

        private async Task ObserveFadeAsync(Slot slot, Playback playback, CancellationTokenSource fade, float target, float duration)
        {
            try
            {
                await slot.Voice.FadeVolumeAsync(slot.Voice.FadeScale, target, duration, fade.Token);
            }
            catch (OperationCanceledException) when (fade.IsCancellationRequested) { }
            catch (Exception error)
            {
                _logger?.Write(LogLevel.Warning, "音频淡变失败。", error);
            }
            finally
            {
                lock (_gate)
                {
                    if (slot.Playback == playback && playback.Fade == fade)
                    {
                        playback.Fade = null;
                        if (target == 0f) End(slot);
                    }
                    fade.Dispose();
                }
            }
        }

        private static void CancelFade(Playback playback)
        {
            CancellationTokenSource fade = playback.Fade;
            playback.Fade = null;
            fade?.Cancel();
        }

        private AudioHandle Warn(ErrorCode code, string message, Exception error = null)
        {
            _logger?.Write(LogLevel.Warning, $"[{code}] {message}", error);
            return default;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AudioService));
        }

        private sealed class BusState
        {
            internal BusState(IReadOnlyList<IAudioVoice> voices)
            {
                Slots = new Slot[voices.Count];
                for (int i = 0; i < voices.Count; i++) Slots[i] = new Slot(voices[i], i);
            }

            internal readonly Slot[] Slots;
            internal float Volume = 1f;
            internal bool Muted;
            internal int Next;
            internal long Generation;
        }

        private sealed class Slot
        {
            internal Slot(IAudioVoice voice, int index)
            {
                Voice = voice ?? throw new ArgumentNullException(nameof(voice));
                Index = index;
            }

            internal readonly IAudioVoice Voice;
            internal readonly int Index;
            internal Playback Playback;
        }

        private sealed class Playback
        {
            internal Playback(AudioHandle handle, AudioCueDescriptor cue, AudioPlayOptions options)
            {
                Handle = handle;
                Cue = cue;
                Options = options;
            }

            internal readonly AudioHandle Handle;
            internal readonly AudioCueDescriptor Cue;
            internal readonly AudioPlayOptions Options;
            internal bool FadingOut;
            internal CancellationTokenSource Fade;
        }
    }
}
