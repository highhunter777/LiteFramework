using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>调度音效播放、背景音乐切换和总线混音。</summary>
    public interface IAudioService : IDisposable
    {
        ValueTask<AudioHandle> PlayAsync(string cueId, AudioPlayOptions options = default, CancellationToken ct = default);
        ValueTask<AudioHandle> PlayBgmAsync(string cueId, float crossfadeSeconds = 0.5f, CancellationToken ct = default);
        void Stop(AudioHandle handle, float fadeOutSeconds = 0f);
        void StopBus(AudioBus bus, float fadeOutSeconds = 0f);
        void StopAll();
        void SetBusVolume(AudioBus bus, float volume);
        float GetBusVolume(AudioBus bus);
        void SetBusMuted(AudioBus bus, bool muted);
        bool IsBusMuted(AudioBus bus);
    }
}
