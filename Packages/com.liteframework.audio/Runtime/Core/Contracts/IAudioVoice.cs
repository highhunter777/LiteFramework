using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>控制后端的单个可复用播放声道。</summary>
    public interface IAudioVoice
    {
        bool IsPlaying { get; }
        float FadeScale { get; }

        /// <summary>启动播放，并分别设置基础音量与起始淡变系数。</summary>
        void ConfigureAndPlay(object clip, AudioCueDescriptor cue, AudioPlayOptions options,
            float pitch, float effectiveVolume, float initialScale);

        void SetEffectiveVolume(float volume);
        void Stop();

        /// <summary>改变淡变系数，淡出至零后停止播放。</summary>
        ValueTask FadeVolumeAsync(float fromScale, float toScale, float durationSeconds, CancellationToken ct);
    }
}
