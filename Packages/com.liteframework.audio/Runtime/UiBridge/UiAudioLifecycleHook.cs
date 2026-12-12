using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Logging;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.Audio.UiBridge
{
    /// <summary>在窗口打开和关闭前触发配置的提示音。</summary>
    public sealed class UiAudioLifecycleHook : IUiLifecycleHook
    {
        private readonly UiAudioFeedbackSink _feedback;

        public UiAudioLifecycleHook(IAudioService audio, ILogger logger = null)
        {
            _feedback = new UiAudioFeedbackSink(audio, logger);
        }

        public ValueTask OnBeforeOpen(UiWindowContext context, CancellationToken ct)
        {
            _feedback.PlayCue(context.Descriptor.OpenCue);
            return default;
        }

        public ValueTask OnAfterOpen(UiWindowContext context, CancellationToken ct) => default;

        public ValueTask OnBeforeClose(UiWindowContext context, CancellationToken ct)
        {
            _feedback.PlayCue(context.Descriptor.CloseCue);
            return default;
        }

        public ValueTask OnAfterClose(UiWindowContext context, CancellationToken ct) => default;
    }
}
