using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Asset;
using UnityEngine;

namespace LiteFramework.Audio.Unity
{
    /// <summary>在 Unity 主线程管理音源池和音频资源租约。</summary>
    public sealed class UnityAudioBackend : IAudioBackend, IDisposable
    {
        private readonly IAssetService _assets;
        private readonly GameObject _root;
        private readonly Dictionary<AudioBus, IReadOnlyList<IAudioVoice>> _pools = new();
        private readonly Dictionary<string, AssetLease<AudioClip>> _clips = new(StringComparer.Ordinal);
        private long _cacheGeneration;
        private bool _disposed;

        public UnityAudioBackend(IAssetService assets, UnityAudioBackendOptions options = null)
        {
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            options ??= new UnityAudioBackendOptions();
            _root = new GameObject("[Audio]");
            try
            {
                foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
                {
                    if (bus == AudioBus.Master) continue;
                    var voices = new IAudioVoice[options.GetCapacity(bus)];
                    var group = new GameObject(bus.ToString());
                    group.transform.SetParent(_root.transform, false);
                    options.MixerGroups.TryGetValue(bus, out var mixerGroup);
                    for (int i = 0; i < voices.Length; i++)
                    {
                        var child = new GameObject($"声道 {i + 1}");
                        child.transform.SetParent(group.transform, false);
                        var source = child.AddComponent<AudioSource>();
                        source.playOnAwake = false;
                        source.outputAudioMixerGroup = mixerGroup;
                        voices[i] = new UnityAudioVoice(source);
                    }
                    _pools.Add(bus, Array.AsReadOnly(voices));
                }
                if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(_root);
            }
            catch
            {
                DestroyRoot();
                throw;
            }
        }

        public async ValueTask<object> LoadClipAsync(string assetAddress, CancellationToken ct)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(assetAddress)) throw new ArgumentException("资源地址不能为空。", nameof(assetAddress));
            ct.ThrowIfCancellationRequested();
            if (_clips.TryGetValue(assetAddress, out var cached)) return cached.Asset;

            long generation = _cacheGeneration;
            AssetLease<AudioClip> lease = await _assets.LoadAsync<AudioClip>(assetAddress, ct);
            try
            {
                ThrowIfDisposed();
                ct.ThrowIfCancellationRequested();
                if (lease == null || generation != _cacheGeneration) return null;
                if (_clips.TryGetValue(assetAddress, out cached)) return cached.Asset;

                AudioClip clip = lease.Asset;
                if (clip == null) return null;
                _clips.Add(assetAddress, lease);
                lease = null;
                return clip;
            }
            finally
            {
                lease?.Dispose();
            }
        }

        public IReadOnlyList<IAudioVoice> GetVoices(AudioBus bus)
        {
            ThrowIfDisposed();
            if (bus == AudioBus.Master) return Array.Empty<IAudioVoice>();
            return _pools.TryGetValue(bus, out var voices) ? voices : throw new ArgumentOutOfRangeException(nameof(bus));
        }

        public void ReleaseClipCache()
        {
            ThrowIfDisposed();
            ReleaseClips();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                ReleaseClips();
            }
            finally
            {
                _pools.Clear();
                DestroyRoot();
            }
        }

        private void ReleaseClips()
        {
            _cacheGeneration++;
            foreach (var pool in _pools.Values)
                foreach (IAudioVoice voice in pool)
                    voice.Stop();

            var leases = new List<AssetLease<AudioClip>>(_clips.Values);
            _clips.Clear();
            List<Exception> failures = null;
            foreach (var lease in leases)
            {
                try { lease.Dispose(); }
                catch (Exception error)
                {
                    failures ??= new List<Exception>();
                    failures.Add(error);
                }
            }
            if (failures != null) throw new AggregateException("归还音频资源租约失败。", failures);
        }

        private void DestroyRoot()
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(_root);
            else UnityEngine.Object.DestroyImmediate(_root);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UnityAudioBackend));
        }
    }
}
