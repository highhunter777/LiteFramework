using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Audio.Core;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Clock;
using LiteFramework.Gameplay.Gas.Core;
using LiteFramework.Gameplay.Gas.CueBridge;
using LiteFramework.Gameplay.Gas.Unity;
using LiteFramework.Vfx.Unity;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace LiteFramework.Gameplay.Gas.Tests
{
    /// <summary>验证提示到媒体服务的映射和两种句柄的独立回收。</summary>
    public sealed class GasCueMediaBridgeTests
    {
        private static readonly AssetKey FlameVfx = new AssetKey("flame.prefab");
        private static readonly AssetKey FlameClip = new AssetKey("flame.clip");

        [Test]
        public void RemovedStopsOnlyTheMediaForItsEffect()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag parent = registry.Register("Cue.Buff");
            GameplayTag cue = registry.Register("Cue.Buff.Fire");
            using var core = new AbilitySystemCore(registry);
            using var router = new GameplayCueRouter(core);
            using var vfx = new VfxProbe();
            var backend = new AudioProbe();
            using IAudioService audio = CreateAudio(backend);
            using var bridge = new GasCueMediaBridge(router,
                new[] { new GasCueBinding(parent, FlameVfx, "flame") }, vfx, audio);

            var effect = new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite, cueTags: new[] { cue });
            core.TryApplyEffect(effect, out var first);
            core.TryApplyEffect(effect, out var second);
            Assert.That(vfx.Requests, Is.EqualTo(new[] { FlameVfx, FlameVfx }));
            Assert.That(backend.Requests, Is.EqualTo(new[] { FlameClip, FlameClip }));
            Assert.That(backend.Voices[0].IsPlaying && backend.Voices[1].IsPlaying, Is.True);

            core.RemoveEffect(second);
            Assert.That(vfx.Stops, Is.EqualTo(new[] { new VfxHandle(2, 1) }));
            Assert.That(backend.Voices[0].IsPlaying, Is.True);
            Assert.That(backend.Voices[1].IsPlaying, Is.False);
            core.RemoveEffect(first);
            Assert.That(vfx.Stops, Is.EqualTo(new[] { new VfxHandle(2, 1), new VfxHandle(1, 1) }));
            Assert.That(backend.Voices[0].IsPlaying, Is.False);
        }

        [UnityTest]
        public IEnumerator RemovedDuringLoadStopsLateHandles()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag cue = registry.Register("Cue.Delayed");
            using var core = new AbilitySystemCore(registry);
            using var router = new GameplayCueRouter(core);
            using var vfx = new VfxProbe { Pending = new TaskCompletionSource<VfxHandle>() };
            var backend = new AudioProbe { Pending = new TaskCompletionSource<object>() };
            using IAudioService audio = CreateAudio(backend);
            using var bridge = new GasCueMediaBridge(router,
                new[] { new GasCueBinding(cue, FlameVfx, "flame") }, vfx, audio);
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                cueTags: new[] { cue }), out var handle);

            core.RemoveEffect(handle);
            Assert.That(vfx.Stops, Is.Empty);
            Assert.That(backend.Voices[0].Started, Is.Zero);
            var late = new VfxHandle(7, 1);
            vfx.Pending.SetResult(late);
            backend.Pending.SetResult(new object());
            for (int frame = 0; frame < 30 && (vfx.Stops.Count == 0 || backend.Voices[0].Stopped == 0); frame++)
                yield return null;

            Assert.That(vfx.Stops, Is.EqualTo(new[] { late }));
            Assert.That(backend.Voices[0].Started, Is.EqualTo(1));
            Assert.That(backend.Voices[0].Stopped, Is.EqualTo(1));
            Assert.That(backend.Voices[0].IsPlaying, Is.False);
        }

        private static IAudioService CreateAudio(AudioProbe backend)
        {
            var cues = new AudioCueRegistry();
            cues.Register(new AudioCueDescriptor("flame", FlameClip, AudioBus.Sfx, loop: true));
            return new AudioService(cues, backend, new FakeTimeProvider());
        }

        /// <summary>记录特效请求和停止动作，并允许手动完成加载。</summary>
        private sealed class VfxProbe : IVfxService
        {
            public readonly List<AssetKey> Requests = new();
            public readonly List<VfxHandle> Stops = new();
            public TaskCompletionSource<VfxHandle> Pending;
            public int ActiveCount => Requests.Count - Stops.Count;

            public ValueTask<VfxHandle> PlayAsync(VfxPlayRequest request, CancellationToken ct = default)
            {
                Requests.Add(request.AssetKey);
                return Pending == null ? new ValueTask<VfxHandle>(new VfxHandle(Requests.Count, 1)) :
                    new ValueTask<VfxHandle>(Pending.Task);
            }

            public bool Stop(VfxHandle handle, bool immediate = false) { Stops.Add(handle); return true; }
            public void StopAll(bool immediate = false) { }
            public void StopAll(object owner, bool immediate = false) { }
            public bool IsAlive(VfxHandle handle) => !Stops.Contains(handle);
            public void Dispose() { }
        }

        /// <summary>为实际音频服务提供可控的资源加载和独立声道。</summary>
        private sealed class AudioProbe : IAudioBackend
        {
            public readonly VoiceProbe[] Voices = { new VoiceProbe(), new VoiceProbe() };
            public readonly List<AssetKey> Requests = new();
            public TaskCompletionSource<object> Pending;

            public ValueTask<object> LoadClipAsync(AssetKey assetKey, CancellationToken ct)
            {
                Requests.Add(assetKey);
                return Pending == null ? new ValueTask<object>(new object()) : new ValueTask<object>(Pending.Task);
            }

            public IReadOnlyList<IAudioVoice> GetVoices(AudioBus bus) =>
                bus == AudioBus.Sfx ? Voices : System.Array.Empty<IAudioVoice>();
            public void ReleaseClipCache() { }
        }

        /// <summary>记录每个音频声道各自的播放和停止。</summary>
        private sealed class VoiceProbe : IAudioVoice
        {
            public bool IsPlaying { get; private set; }
            public float FadeScale => 1;
            public int Started { get; private set; }
            public int Stopped { get; private set; }

            public void ConfigureAndPlay(object clip, AudioCueDescriptor cue, AudioPlayOptions options,
                float pitch, float effectiveVolume, float initialScale)
            {
                IsPlaying = true;
                Started++;
            }

            public void SetEffectiveVolume(float volume) { }
            public void Stop()
            {
                if (IsPlaying) Stopped++;
                IsPlaying = false;
            }

            public ValueTask FadeVolumeAsync(float fromScale, float toScale, float durationSeconds, CancellationToken ct) =>
                default;
        }
    }
}
