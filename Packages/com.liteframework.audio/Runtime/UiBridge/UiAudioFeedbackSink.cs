using System;
using System.Threading.Tasks;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Logging;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.Audio.UiBridge
{
    /// <summary>将控件反馈键转发给音频服务，并记录异步播放失败。</summary>
    public sealed class UiAudioFeedbackSink : IUiFeedbackSink
    {
        private readonly IAudioService _audio;
        private readonly ILogger _logger;

        public UiAudioFeedbackSink(IAudioService audio, ILogger logger = null)
        {
            _audio = audio ?? throw new ArgumentNullException(nameof(audio));
            _logger = logger;
        }

        public void PlayCue(string cueId)
        {
            if (!string.IsNullOrWhiteSpace(cueId)) _ = PlayAsync(cueId);
        }

        private async Task PlayAsync(string cueId)
        {
            try { await _audio.PlayAsync(cueId); }
            catch (Exception error)
            {
                try { _logger?.Write(LogLevel.Warning, $"界面音效播放失败：{cueId}。", error); }
                catch (Exception) { }
            }
        }
    }
}
