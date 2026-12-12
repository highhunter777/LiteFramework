using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Logging;
using LiteFramework.Core.Settings;
using NUnit.Framework;

namespace LiteFramework.Audio.Core.Tests
{
    /// <summary>通过可控时钟与声道验证播放调度、混音和设置同步。</summary>
    public sealed class AudioServiceTests
    {
        private AudioCueRegistry _registry;
        private FakeBackend _backend;
        private FakeTimeProvider _time;
        private AudioService _audio;

        [SetUp]
        public void SetUp()
        {
            _registry = new AudioCueRegistry();
            _backend = new FakeBackend();
            _time = new FakeTimeProvider();
            _audio = new AudioService(_registry, _backend, _time, random: () => 0.25d);
        }

        [TearDown]
        public void TearDown() => _audio.Dispose();

        [Test]
        public void RegistryValidatesWholeBatchAndSupportsExplicitOverwrite()
        {
            Add("existing");
            var fresh = new AudioCueDescriptor("fresh", new AssetKey("clip"), AudioBus.Ui);
            var replacement = new AudioCueDescriptor("existing", new AssetKey("replacement"), AudioBus.Ui);
            Assert.Throws<InvalidOperationException>(() => _registry.RegisterRange(new[] { fresh, replacement }));
            Assert.That(_registry.TryGet("fresh", out _), Is.False);
            Assert.Throws<InvalidOperationException>(() => _registry.RegisterRange(new[] { fresh, fresh }, overwrite: true));
            _registry.RegisterRange(new[] { fresh, replacement }, overwrite: true);
            Assert.That(_registry.TryGet("existing", out var cue), Is.True);
            Assert.That(cue, Is.SameAs(replacement));
        }

        [Test]
        public void CooldownUsesElapsedTimeAndSurvivesStopping() => Task.Run(CooldownUsesElapsedTimeAndSurvivesStoppingAsync).GetAwaiter().GetResult();

        private async Task CooldownUsesElapsedTimeAndSurvivesStoppingAsync()
        {
            Add("tap", cooldown: 1f);
            AudioHandle first = await _audio.PlayAsync("tap");
            _audio.Stop(first);
            _time.Advance(TimeSpan.FromMilliseconds(999));
            Assert.That((await _audio.PlayAsync("tap")).IsValid, Is.False);
            Assert.That(_backend.LoadCount, Is.EqualTo(1));
            _time.Advance(TimeSpan.FromMilliseconds(1));
            Assert.That((await _audio.PlayAsync("tap")).Id, Is.GreaterThan(first.Id));
        }

        [Test]
        public void ConcurrentLoadsRespectCapAndReclaimFinishedVoice() => Task.Run(ConcurrentLoadsRespectCapAndReclaimFinishedVoiceAsync).GetAwaiter().GetResult();

        private async Task ConcurrentLoadsRespectCapAndReclaimFinishedVoiceAsync()
        {
            Add("tap", maxConcurrent: 1);
            var loading = new TaskCompletionSource<object>();
            _backend.Load = _ => new ValueTask<object>(loading.Task);
            Task<AudioHandle> first = _audio.PlayAsync("tap").AsTask();
            Task<AudioHandle> second = _audio.PlayAsync("tap").AsTask();
            loading.SetResult(new object());
            AudioHandle[] results = await Task.WhenAll(first, second);
            Assert.That(results.Count(handle => handle.IsValid), Is.EqualTo(1));

            FakeVoice voice = _backend.Voices(AudioBus.Sfx).Single(item => item.IsPlaying);
            voice.IsPlaying = false;
            Assert.That((await _audio.PlayAsync("tap")).IsValid, Is.True);
        }

        [Test]
        public void PoolRotatesIdleVoicesAndPreemptsOnlyLowerPriority() => Task.Run(PoolRotatesIdleVoicesAndPreemptsOnlyLowerPriorityAsync).GetAwaiter().GetResult();

        private async Task PoolRotatesIdleVoicesAndPreemptsOnlyLowerPriorityAsync()
        {
            Add("low", priority: 1);
            Add("medium", priority: 2);
            Add("high", priority: 3);
            var voices = _backend.Voices(AudioBus.Sfx);
            AudioHandle first = await _audio.PlayAsync("low");
            _audio.Stop(first);
            AudioHandle second = await _audio.PlayAsync("medium");
            Assert.That(voices[1].Cue.CueId, Is.EqualTo("medium"));
            AudioHandle third = await _audio.PlayAsync("low");
            Assert.That(voices[0].Cue.CueId, Is.EqualTo("low"));
            Assert.That((await _audio.PlayAsync("low")).IsValid, Is.False);

            AudioHandle high = await _audio.PlayAsync("high");
            Assert.That(high.Id, Is.GreaterThan(third.Id));
            Assert.That(voices[0].Cue.CueId, Is.EqualTo("high"));
            _audio.Stop(third);
            _audio.Stop(default);
            Assert.That(voices[0].IsPlaying, Is.True);
            _audio.Stop(second);
            Assert.That(voices[1].IsPlaying, Is.False);
        }

        [Test]
        public void HandleFromAnotherServiceCannotStopCurrentPlayback()
        {
            Add("tap");
            using var other = new AudioService(_registry, new FakeBackend(), _time);
            AudioHandle stale = other.PlayAsync("tap").GetAwaiter().GetResult();
            AudioHandle current = _audio.PlayAsync("tap").GetAwaiter().GetResult();
            _audio.Stop(stale);
            Assert.That(current.Id, Is.GreaterThan(stale.Id));
            Assert.That(_backend.Voices(AudioBus.Sfx)[0].IsPlaying, Is.True);
        }

        [Test]
        public void VoiceKeyReplacesSameBusEvenAtCueCap() => Task.Run(VoiceKeyReplacesSameBusEvenAtCueCapAsync).GetAwaiter().GetResult();

        private async Task VoiceKeyReplacesSameBusEvenAtCueCapAsync()
        {
            Add("tap", maxConcurrent: 1);
            Add("uiTap", AudioBus.Ui);
            var options = new AudioPlayOptions(voiceKey: "button");
            AudioHandle first = await _audio.PlayAsync("tap", options);
            AudioHandle ui = await _audio.PlayAsync("uiTap", options);
            AudioHandle repeat = await _audio.PlayAsync("tap", options);
            _audio.Stop(first);
            Assert.That(repeat.Id, Is.GreaterThan(first.Id));
            Assert.That(_backend.Voices(AudioBus.Sfx)[0].PlayCount, Is.EqualTo(2));
            Assert.That(_backend.Voices(AudioBus.Sfx)[0].IsPlaying, Is.True);
            Assert.That(_backend.Voices(AudioBus.Sfx)[1].PlayCount, Is.Zero);
            Assert.That(ui.IsValid && _backend.Voices(AudioBus.Ui)[0].IsPlaying, Is.True);
        }

        [Test]
        public void PitchUsesInjectedSampleAndExplicitOverride() => Task.Run(PitchUsesInjectedSampleAndExplicitOverrideAsync).GetAwaiter().GetResult();

        private async Task PitchUsesInjectedSampleAndExplicitOverrideAsync()
        {
            _registry.Register(new AudioCueDescriptor("pitch", new AssetKey("clip"), AudioBus.Sfx, pitchMin: 0.5f, pitchMax: 1.5f));
            await _audio.PlayAsync("pitch");
            await _audio.PlayAsync("pitch", new AudioPlayOptions(pitchOverride: 1.2f, volumeScale: 0f));
            var voices = _backend.Voices(AudioBus.Sfx);
            Assert.That(voices[0].Pitch, Is.EqualTo(0.75f));
            Assert.That(voices[0].Volume, Is.EqualTo(1f));
            Assert.That(voices[1].Pitch, Is.EqualTo(1.2f));
            Assert.That(voices[1].Volume, Is.Zero);
        }

        [Test]
        public void BgmReusesCurrentHandleAndCrossfadesWhenTrackChanges() => Task.Run(BgmReusesCurrentHandleAndCrossfadesWhenTrackChangesAsync).GetAwaiter().GetResult();

        private async Task BgmReusesCurrentHandleAndCrossfadesWhenTrackChangesAsync()
        {
            Add("one", AudioBus.Bgm);
            Add("two", AudioBus.Bgm);
            var voices = _backend.Voices(AudioBus.Bgm);
            AudioHandle first = await _audio.PlayBgmAsync("one", 0f);
            Assert.That((await _audio.PlayBgmAsync("one")).Id, Is.EqualTo(first.Id));
            Assert.That(_backend.LoadCount, Is.EqualTo(1));

            AudioHandle second = await _audio.PlayBgmAsync("two", 0.75f);
            Assert.That(second.Id, Is.GreaterThan(first.Id));
            Assert.That(voices[0].Fade, Is.EqualTo((1f, 0f, 0.75f)));
            Assert.That(voices[1].Fade, Is.EqualTo((0f, 1f, 0.75f)));
            Assert.That(voices.All(voice => voice.IsPlaying), Is.True);
            voices[0].FinishFade();
            voices[1].FinishFade();
            Assert.That(voices[0].IsPlaying, Is.False);
            Assert.That(voices[1].IsPlaying, Is.True);
            Assert.That((await _audio.PlayBgmAsync("two")).Id, Is.EqualTo(second.Id));
        }

        [Test]
        public void FadingOutStartsAtCurrentScaleAndCannotStopReplacement() => Task.Run(FadingOutStartsAtCurrentScaleAndCannotStopReplacementAsync).GetAwaiter().GetResult();

        private async Task FadingOutStartsAtCurrentScaleAndCannotStopReplacementAsync()
        {
            Add("tap");
            var options = new AudioPlayOptions(fadeInSeconds: 2f, voiceKey: "button");
            AudioHandle first = await _audio.PlayAsync("tap", options);
            FakeVoice voice = _backend.Voices(AudioBus.Sfx)[0];
            voice.FadeScale = 0.3f;
            _audio.Stop(first, 1f);
            Assert.That(voice.Fade, Is.EqualTo((0.3f, 0f, 1f)));
            AudioHandle second = await _audio.PlayAsync("tap", options);
            Assert.That(second.Id, Is.GreaterThan(first.Id));
            Assert.That(voice.IsPlaying, Is.True);
            Assert.That(voice.Fade, Is.EqualTo((0f, 1f, 2f)));
        }

        [Test]
        public void MasterAndTrackMixComposeWithCueAndOptions() => Task.Run(MasterAndTrackMixComposeWithCueAndOptionsAsync).GetAwaiter().GetResult();

        private async Task MasterAndTrackMixComposeWithCueAndOptionsAsync()
        {
            Add("tap", volume: 0.5f);
            Add("uiTap", AudioBus.Ui);
            _audio.SetBusVolume(AudioBus.Master, 0.5f);
            _audio.SetBusVolume(AudioBus.Sfx, 0.4f);
            await _audio.PlayAsync("tap", new AudioPlayOptions(volumeScale: 0.5f));
            await _audio.PlayAsync("uiTap");
            FakeVoice sfx = _backend.Voices(AudioBus.Sfx)[0];
            FakeVoice ui = _backend.Voices(AudioBus.Ui)[0];
            Assert.That(sfx.Volume, Is.EqualTo(0.05f).Within(0.0001f));
            _audio.SetBusMuted(AudioBus.Sfx, true);
            Assert.That(sfx.Volume, Is.Zero);
            Assert.That(ui.Volume, Is.EqualTo(0.5f));
            _audio.SetBusMuted(AudioBus.Master, true);
            _audio.SetBusMuted(AudioBus.Sfx, false);
            Assert.That(sfx.Volume, Is.Zero);
            Assert.That(ui.Volume, Is.Zero);
            _audio.SetBusMuted(AudioBus.Master, false);
            Assert.That(sfx.Volume, Is.EqualTo(0.05f).Within(0.0001f));
            Assert.That(_audio.GetBusVolume(AudioBus.Sfx), Is.EqualTo(0.4f));
        }

        [Test]
        public void StopBusInvalidatesPendingLoadAndDisposeIsIdempotent() => Task.Run(StopBusInvalidatesPendingLoadAndDisposeIsIdempotentAsync).GetAwaiter().GetResult();

        private async Task StopBusInvalidatesPendingLoadAndDisposeIsIdempotentAsync()
        {
            Add("tap");
            await _audio.PlayAsync("tap");
            var loading = new TaskCompletionSource<object>();
            _backend.Load = _ => new ValueTask<object>(loading.Task);
            Task<AudioHandle> pending = _audio.PlayAsync("tap").AsTask();
            _audio.StopBus(AudioBus.Sfx);
            loading.SetResult(new object());
            Assert.That((await pending).IsValid, Is.False);
            Assert.That(_backend.Voices(AudioBus.Sfx).Any(voice => voice.IsPlaying), Is.False);

            var closing = new TaskCompletionSource<object>();
            _backend.Load = _ => new ValueTask<object>(closing.Task);
            Task<AudioHandle> inFlight = _audio.PlayAsync("tap").AsTask();
            _audio.Dispose();
            _audio.Dispose();
            closing.SetResult(new object());
            await ThrowsAsync<ObjectDisposedException>(inFlight);
            Assert.Throws<ObjectDisposedException>(() => _audio.StopAll());
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
        }

        [Test]
        public void CancelledLoadDoesNotStartVoiceOrConsumeCooldown() => Task.Run(CancelledLoadDoesNotStartVoiceOrConsumeCooldownAsync).GetAwaiter().GetResult();

        private async Task CancelledLoadDoesNotStartVoiceOrConsumeCooldownAsync()
        {
            Add("tap", cooldown: 5f);
            var loading = new TaskCompletionSource<object>();
            _backend.Load = _ => new ValueTask<object>(loading.Task);
            using var cancellation = new CancellationTokenSource();
            Task<AudioHandle> pending = _audio.PlayAsync("tap", ct: cancellation.Token).AsTask();
            cancellation.Cancel();
            loading.SetResult(new object());
            await ThrowsAsync<OperationCanceledException>(pending);
            Assert.That((await _audio.PlayAsync("tap")).IsValid, Is.True);
        }

        [Test]
        public void ContentErrorsWarnAndReturnInvalidHandles() => Task.Run(ContentErrorsWarnAndReturnInvalidHandlesAsync).GetAwaiter().GetResult();

        private async Task ContentErrorsWarnAndReturnInvalidHandlesAsync()
        {
            var logger = new RecordingLogger();
            using var audio = new AudioService(_registry, _backend, _time, logger);
            Assert.That((await audio.PlayAsync("missing")).IsValid, Is.False);
            Add("tap");
            _backend.Load = _ => new ValueTask<object>((object)null);
            Assert.That((await audio.PlayAsync("tap")).IsValid, Is.False);
            Assert.That(logger.Messages[0], Does.Contain(AudioErrorCodes.CueNotRegistered.Value));
            Assert.That(logger.Messages[1], Does.Contain(AudioErrorCodes.InvalidClip.Value));
        }

        [Test]
        public void SettingsSynchronizeAllBusesAndSaveOnRequest() => Task.Run(SettingsSynchronizeAllBusesAndSaveOnRequestAsync).GetAwaiter().GetResult();

        private async Task SettingsSynchronizeAllBusesAndSaveOnRequestAsync()
        {
            var settings = new MemorySettings();
            settings.Get("audio.master.volume", 1f).Value = 0.7f;
            using var binder = new AudioSettingsBinder(_audio, settings);
            Assert.That(_audio.GetBusVolume(AudioBus.Master), Is.EqualTo(0.7f));

            foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
            {
                string key = "audio." + bus.ToString().ToLowerInvariant();
                ISetting<float> volume = settings.Get(key + ".volume", 1f);
                ISetting<bool> mute = settings.Get(key + ".muted", false);
                volume.Value = 0.2f;
                mute.Value = true;
                Assert.That(_audio.GetBusVolume(bus), Is.EqualTo(0.2f));
                Assert.That(_audio.IsBusMuted(bus), Is.True);
                _audio.SetBusVolume(bus, 0.4f);
                _audio.SetBusMuted(bus, false);
                Assert.That(volume.Value, Is.EqualTo(0.4f));
                Assert.That(mute.Value, Is.False);
            }

            binder.Save();
            await binder.SaveAsync();
            Assert.That(settings.SaveCount, Is.EqualTo(2));
            binder.Dispose();
            settings.Get("audio.master.volume", 1f).Value = 0.9f;
            Assert.That(_audio.GetBusVolume(AudioBus.Master), Is.EqualTo(0.4f));
        }

        private static async Task ThrowsAsync<TException>(Task pending) where TException : Exception
        {
            try
            {
                await pending;
                Assert.Fail($"应抛出 {typeof(TException).Name}。");
            }
            catch (TException) { }
        }

        private void Add(string id, AudioBus bus = AudioBus.Sfx, float volume = 1f,
            int priority = 0, float cooldown = 0f, int maxConcurrent = 0)
        {
            _registry.Register(new AudioCueDescriptor(id, new AssetKey(id), bus, volume: volume, loop: true,
                priority: priority, cooldownSeconds: cooldown, maxConcurrent: maxConcurrent));
        }

        private sealed class FakeBackend : IAudioBackend
        {
            private readonly Dictionary<AudioBus, FakeVoice[]> _voices = new()
            {
                [AudioBus.Bgm] = new[] { new FakeVoice(), new FakeVoice() },
                [AudioBus.Sfx] = new[] { new FakeVoice(), new FakeVoice() },
                [AudioBus.Ui] = new[] { new FakeVoice() },
                [AudioBus.Voice] = new[] { new FakeVoice() }
            };

            internal Func<AssetKey, ValueTask<object>> Load = _ => new ValueTask<object>(new object());
            internal int LoadCount;
            internal int ReleaseCount;

            public ValueTask<object> LoadClipAsync(AssetKey assetKey, CancellationToken ct)
            {
                LoadCount++;
                return Load(assetKey);
            }

            internal FakeVoice[] Voices(AudioBus bus) => _voices[bus];
            public IReadOnlyList<IAudioVoice> GetVoices(AudioBus bus) => Voices(bus);
            public void ReleaseClipCache() => ReleaseCount++;
        }

        private sealed class FakeVoice : IAudioVoice
        {
            private TaskCompletionSource<bool> _fadeCompletion;
            public bool IsPlaying { get; set; }
            public float FadeScale { get; set; }
            internal AudioCueDescriptor Cue;
            internal int PlayCount;
            internal float Pitch;
            internal float Volume;
            internal (float From, float To, float Duration) Fade;

            public void ConfigureAndPlay(object clip, AudioCueDescriptor cue, AudioPlayOptions options,
                float pitch, float effectiveVolume, float initialScale)
            {
                Cue = cue;
                Pitch = pitch;
                Volume = effectiveVolume;
                FadeScale = initialScale;
                IsPlaying = true;
                PlayCount++;
            }

            public void SetEffectiveVolume(float volume) => Volume = volume;
            public void Stop() => IsPlaying = false;

            public async ValueTask FadeVolumeAsync(float fromScale, float toScale, float durationSeconds, CancellationToken ct)
            {
                Fade = (fromScale, toScale, durationSeconds);
                var completion = new TaskCompletionSource<bool>();
                _fadeCompletion = completion;
                using (ct.Register(() => completion.TrySetCanceled()))
                    await completion.Task;
                FadeScale = toScale;
                if (toScale == 0f) Stop();
            }

            internal void FinishFade() => _fadeCompletion.SetResult(true);
        }

        private sealed class RecordingLogger : ILogger
        {
            internal readonly List<string> Messages = new();
            public bool IsEnabled(LogLevel level) => true;
            public void Write(LogLevel level, string message, Exception exception = null) => Messages.Add(message);
        }

        private sealed class MemorySettings : ISettingService
        {
            private readonly Dictionary<string, object> _values = new();
            public bool IsDirty => true;
            internal int SaveCount;

            public ISetting<T> Get<T>(string key, T defaultValue = default)
            {
                if (!_values.TryGetValue(key, out object setting))
                {
                    setting = new Entry<T>(key, defaultValue);
                    _values.Add(key, setting);
                }
                return (ISetting<T>)setting;
            }

            public void Load() { }
            public Task LoadAsync(CancellationToken ct = default) => Task.CompletedTask;
            public void Save() => SaveCount++;
            public Task SaveAsync(CancellationToken ct = default)
            {
                Save();
                return Task.CompletedTask;
            }
            public void SaveIfDirty() => Save();
            public Task SaveIfDirtyAsync(CancellationToken ct = default) => SaveAsync(ct);

            private sealed class Entry<T> : ISetting<T>
            {
                private T _value;

                internal Entry(string key, T value)
                {
                    Key = key;
                    _value = value;
                }

                public string Key { get; }
                public T Value
                {
                    get => _value;
                    set
                    {
                        if (EqualityComparer<T>.Default.Equals(_value, value)) return;
                        _value = value;
                        Changed?.Invoke(value);
                    }
                }

                public event Action<T> Changed;
            }
        }
    }
}
