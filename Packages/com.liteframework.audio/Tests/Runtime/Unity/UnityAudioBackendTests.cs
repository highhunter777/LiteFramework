using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Audio.Core;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Clock;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace LiteFramework.Audio.Unity.Tests
{
    /// <summary>使用实际音源验证资源租约、播放控制、淡变和三维定位。</summary>
    public sealed class UnityAudioBackendTests
    {
        [UnityTest]
        public IEnumerator PlaysSpatialClipAndResetsSourceWhenReused()
        {
            AudioClip clip = AudioClip.Create("空间音效", 44100, 1, 44100, false);
            var assets = new ClipAssets(clip);
            var backend = new UnityAudioBackend(assets, new UnityAudioBackendOptions { SfxVoices = 1 });
            var registry = new AudioCueRegistry();
            registry.Register(new AudioCueDescriptor("sound", new AssetKey("clip"), AudioBus.Sfx, loop: true));
            var audio = new AudioService(registry, backend, new SystemTimeProvider());
            GameObject root = GameObject.Find("[Audio]");
            try
            {
                AudioSource source = root.transform.Find("Sfx").GetComponentInChildren<AudioSource>();
                var spatial = new AudioPlayOptions(pitchOverride: 0.8f, spatialBlend: 1f, position: new AudioPosition(2f, 3f, 4f));
                AudioHandle handle = audio.PlayAsync("sound", spatial).GetAwaiter().GetResult();
                yield return null;
                Assert.That(source.isPlaying, Is.True);
                Assert.That(source.clip, Is.SameAs(clip));
                Assert.That(source.loop, Is.True);
                Assert.That(source.pitch, Is.EqualTo(0.8f));
                Assert.That(source.spatialBlend, Is.EqualTo(1f));
                Assert.That(source.transform.position, Is.EqualTo(new Vector3(2f, 3f, 4f)));

                audio.Stop(handle);
                Assert.That(source.isPlaying, Is.False);
                Assert.That(source.clip, Is.Null);
                registry.Register(new AudioCueDescriptor("flat", new AssetKey("clip"), AudioBus.Sfx));
                Assert.That(audio.PlayAsync("flat").GetAwaiter().GetResult().IsValid, Is.True);
                Assert.That(source.pitch, Is.EqualTo(1f));
                Assert.That(source.loop, Is.False);
                Assert.That(source.spatialBlend, Is.Zero);
                Assert.That(source.transform.localPosition, Is.EqualTo(Vector3.zero));
                Assert.That(assets.Loaded, Is.EqualTo(1));
                Assert.That(assets.Released, Is.Zero);
                audio.Dispose();
                Assert.That(assets.Released, Is.EqualTo(1));
                Assert.That(source.isPlaying, Is.False);
            }
            finally
            {
                audio.Dispose();
                backend.Dispose();
                UnityEngine.Object.Destroy(clip);
            }
            yield return null;
            Assert.That(root == null, Is.True);
            Assert.That(assets.Released, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator FadesAtZeroTimeScaleAndAppliesBusVolumeDuringFade()
        {
            AudioClip clip = AudioClip.Create("淡变音效", 44100, 1, 44100, false);
            var assets = new ClipAssets(clip);
            using var backend = new UnityAudioBackend(assets, new UnityAudioBackendOptions { SfxVoices = 1 });
            var registry = new AudioCueRegistry();
            registry.Register(new AudioCueDescriptor("sound", new AssetKey("clip"), AudioBus.Sfx, loop: true));
            using var audio = new AudioService(registry, backend, new SystemTimeProvider());
            AudioSource source = GameObject.Find("[Audio]").transform.Find("Sfx").GetComponentInChildren<AudioSource>();
            float previousTimeScale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                AudioHandle handle = audio.PlayAsync("sound", new AudioPlayOptions(fadeInSeconds: 0.15f)).GetAwaiter().GetResult();
                Assert.That(source.volume, Is.Zero);
                audio.SetBusVolume(AudioBus.Master, 0.4f);
                yield return new WaitForSecondsRealtime(0.25f);
                Assert.That(source.isPlaying, Is.True);
                Assert.That(source.volume, Is.EqualTo(0.4f).Within(0.001f));
                audio.Stop(handle, 0.15f);
                yield return new WaitForSecondsRealtime(0.25f);
                Assert.That(source.isPlaying, Is.False);
                Assert.That(source.clip, Is.Null);
            }
            finally
            {
                Time.timeScale = previousTimeScale;
                UnityEngine.Object.Destroy(clip);
            }
        }

        [UnityTest]
        public IEnumerator ReleasingCacheDuringLoadReturnsLateLease()
        {
            AudioClip clip = AudioClip.Create("延迟音效", 44100, 1, 44100, false);
            var assets = new ClipAssets(clip) { Pending = new TaskCompletionSource<bool>() };
            try
            {
                using var backend = new UnityAudioBackend(assets);
                Task<object> pending = backend.LoadClipAsync(new AssetKey("clip"), default).AsTask();
                backend.ReleaseClipCache();
                assets.Pending.SetResult(true);
                yield return new WaitUntil(() => pending.IsCompleted);
                Assert.That(pending.GetAwaiter().GetResult(), Is.Null);
                Assert.That(assets.Released, Is.EqualTo(1));
                Assert.That(backend.LoadClipAsync(new AssetKey("clip"), default).GetAwaiter().GetResult(), Is.SameAs(clip));
                Assert.That(assets.Loaded, Is.EqualTo(2));
                backend.Dispose();
                Assert.That(assets.Released, Is.EqualTo(2));
            }
            finally
            {
                UnityEngine.Object.Destroy(clip);
            }
        }

        private sealed class ClipAssets : IAssetService
        {
            private readonly AudioClip _clip;
            internal TaskCompletionSource<bool> Pending;
            internal int Loaded;
            internal int Released;

            internal ClipAssets(AudioClip clip) => _clip = clip;

            public async ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
            {
                Loaded++;
                if (Pending != null) await Pending.Task;
                return new AssetLease<T>((T)(object)_clip, () => Released++);
            }

            public ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default)
                where T : class => throw new NotSupportedException();
            public void ReleaseAll() => throw new NotSupportedException();
        }
    }
}
