using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Gameplay.Gas.Core;
using LiteFramework.Gameplay.Gas.Unity;
using LiteFramework.Vfx.Unity;
using UnityEngine;

namespace LiteFramework.Gameplay.Gas.CueBridge
{
    /// <summary>通过注入的媒体服务播放提示，并跟踪持续播放的句柄。</summary>
    public sealed class GasCueMediaBridge : IDisposable
    {
        private readonly GameplayCueRouter _router;
        private readonly IVfxService _vfx;
        private readonly IAudioService _audio;
        private readonly Transform _anchor;
        private readonly Dictionary<GameplayTag, Action<GameplayCueEvent>> _routes = new();
        private readonly Dictionary<(ActiveGameplayEffectHandle, GameplayTag), Playback> _active = new();
        private bool _disposed;

        public GasCueMediaBridge(GameplayCueRouter router, IEnumerable<GasCueBinding> bindings,
            IVfxService vfx = null, IAudioService audio = null, Transform anchor = null)
        {
            _router = router ?? throw new ArgumentNullException(nameof(router));
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            _vfx = vfx;
            _audio = audio;
            _anchor = anchor;

            try
            {
                foreach (GasCueBinding binding in bindings)
                {
                    if (_routes.ContainsKey(binding.CueTag))
                        throw new ArgumentException("提示标签已绑定：" + binding.CueTag, nameof(bindings));
                    Action<GameplayCueEvent> callback = cue => Route(binding, cue);
                    _router.Register(binding.CueTag, callback);
                    _routes.Add(binding.CueTag, callback);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (KeyValuePair<GameplayTag, Action<GameplayCueEvent>> route in _routes)
                _router.Unregister(route.Key, route.Value);
            _routes.Clear();

            foreach (Playback playback in _active.Values) Stop(playback);
            _active.Clear();
        }

        private void Route(GasCueBinding binding, GameplayCueEvent cue)
        {
            if (_disposed) return;
            var key = (cue.EffectHandle, cue.CueTag);
            if (cue.EventType == GameplayCueEventType.Removed)
            {
                if (_active.Remove(key, out Playback removed)) Stop(removed);
                return;
            }

            Playback playback = null;
            if (cue.EventType == GameplayCueEventType.OnActive && binding.StopOnRemoved && cue.EffectHandle.IsValid)
            {
                if (_active.ContainsKey(key)) return;
                playback = new Playback();
                _active.Add(key, playback);
            }

            if (_vfx != null && binding.VfxAssetKey.IsValid)
                _ = PlayVfx(binding.VfxAssetKey, playback);
            if (_audio != null && !string.IsNullOrWhiteSpace(binding.AudioCueId))
                _ = PlayAudio(binding.AudioCueId, playback);
        }

        private async Task PlayVfx(AssetKey assetKey, Playback playback)
        {
            try
            {
                bool hasAnchor = _anchor != null;
                var request = new VfxPlayRequest(assetKey, hasAnchor ? _anchor.position : Vector3.zero,
                    hasAnchor ? _anchor.rotation : Quaternion.identity, playback != null ? _anchor : null);
                VfxHandle handle = await _vfx.PlayAsync(request);
                if (playback == null || handle.Id == 0) return;
                if (playback.Stopped) _vfx.Stop(handle, true);
                else playback.Vfx = handle;
            }
            catch (Exception exception) { Debug.LogWarning("玩法提示特效播放失败：" + exception.Message); }
        }

        private async Task PlayAudio(string cueId, Playback playback)
        {
            try
            {
                AudioHandle handle = await _audio.PlayAsync(cueId);
                if (playback == null || !handle.IsValid) return;
                if (playback.Stopped) _audio.Stop(handle);
                else playback.Audio = handle;
            }
            catch (Exception exception) { Debug.LogWarning("玩法提示音效播放失败：" + exception.Message); }
        }

        private void Stop(Playback playback)
        {
            playback.Stopped = true;
            try
            {
                if (playback.Vfx.Id != 0) _vfx.Stop(playback.Vfx, true);
            }
            catch (Exception exception) { Debug.LogWarning("玩法提示特效停止失败：" + exception.Message); }

            try
            {
                if (playback.Audio.IsValid) _audio.Stop(playback.Audio);
            }
            catch (Exception exception) { Debug.LogWarning("玩法提示音效停止失败：" + exception.Message); }
        }

        /// <summary>在持续提示移除前后跟踪已经返回或仍在加载的媒体句柄。</summary>
        private sealed class Playback
        {
            internal bool Stopped;
            internal VfxHandle Vfx;
            internal AudioHandle Audio;
        }
    }
}
