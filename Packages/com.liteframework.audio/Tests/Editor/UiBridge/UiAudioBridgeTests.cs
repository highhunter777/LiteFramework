using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Logging;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using NUnit.Framework;

namespace LiteFramework.Audio.UiBridge.Tests
{
    /// <summary>验证窗口钩子和控件反馈的触发时机及异常处理。</summary>
    public sealed class UiAudioBridgeTests
    {
        [Test]
        public void NavigationTriggersOnlyConfiguredCuesWithoutWaitingForPlayback() => Task.Run(NavigationTriggersOnlyConfiguredCuesWithoutWaitingForPlaybackAsync).GetAwaiter().GetResult();

        private async Task NavigationTriggersOnlyConfiguredCuesWithoutWaitingForPlaybackAsync()
        {
            var pending = new TaskCompletionSource<AudioHandle>();
            using var audio = new RecordingAudio { Play = () => new ValueTask<AudioHandle>(pending.Task) };
            var windows = new UiWindowRegistry();
            windows.Register(new UiWindowDescriptor("dialog", new AssetKey("view"), openCue: "open", closeCue: "close"));
            windows.Register(new UiWindowDescriptor("silent", new AssetKey("view"), openCue: " "));
            using var ui = new UiService(windows, new ViewBackend(), lifecycleHooks: new[] { new UiAudioLifecycleHook(audio) });

            ValueTask<UiWindowHandle> open = ui.OpenAsync("dialog");
            Assert.That(open.IsCompletedSuccessfully, Is.True);
            UiWindowHandle handle = await open;
            Assert.That(audio.Cues, Is.EqualTo(new[] { "open" }));
            ValueTask<bool> close = ui.CloseAsync(handle);
            Assert.That(close.IsCompletedSuccessfully, Is.True);
            Assert.That(await close, Is.True);
            Assert.That(audio.Cues, Is.EqualTo(new[] { "open", "close" }));

            await ui.CloseAsync(await ui.OpenAsync("silent"));
            Assert.That(audio.Cues, Is.EqualTo(new[] { "open", "close" }));
            pending.SetResult(default);
        }

        [Test]
        public void HookLogsSynchronousFailureAndNavigationStillSucceeds() => Task.Run(HookLogsSynchronousFailureAndNavigationStillSucceedsAsync).GetAwaiter().GetResult();

        private async Task HookLogsSynchronousFailureAndNavigationStillSucceedsAsync()
        {
            var error = new InvalidOperationException("播放失败");
            using var audio = new RecordingAudio { Play = () => throw error };
            var logger = new RecordingLogger();
            var windows = new UiWindowRegistry();
            windows.Register(new UiWindowDescriptor("dialog", new AssetKey("view"), openCue: "open", closeCue: "close"));
            using var ui = new UiService(windows, new ViewBackend(),
                lifecycleHooks: new[] { new UiAudioLifecycleHook(audio, logger) });

            Assert.That(await ui.CloseAsync(await ui.OpenAsync("dialog")), Is.True);
            Assert.That(logger.Errors, Is.EqualTo(new[] { error, error }));
        }

        [Test]
        public void FeedbackForwardsCueAndObservesAsynchronousFailure() => Task.Run(FeedbackForwardsCueAndObservesAsynchronousFailureAsync).GetAwaiter().GetResult();

        private async Task FeedbackForwardsCueAndObservesAsynchronousFailureAsync()
        {
            var pending = new TaskCompletionSource<AudioHandle>();
            using var audio = new RecordingAudio { Play = () => new ValueTask<AudioHandle>(pending.Task) };
            var logger = new RecordingLogger();
            var feedback = new UiAudioFeedbackSink(audio, logger);

            feedback.PlayCue(null);
            feedback.PlayCue(" ");
            Assert.DoesNotThrow(() => feedback.PlayCue("button"));
            Assert.That(audio.Cues, Is.EqualTo(new[] { "button" }));
            var error = new InvalidOperationException("异步播放失败");
            pending.SetException(error);
            await logger.FirstError.Task;
            Assert.That(logger.Errors, Is.EqualTo(new[] { error }));
        }

        private sealed class RecordingAudio : IAudioService
        {
            internal Func<ValueTask<AudioHandle>> Play;
            internal readonly List<string> Cues = new();

            public ValueTask<AudioHandle> PlayAsync(string cueId, AudioPlayOptions options = default, CancellationToken ct = default)
            {
                Cues.Add(cueId);
                return Play();
            }

            public ValueTask<AudioHandle> PlayBgmAsync(string cueId, float crossfadeSeconds = 0.5f, CancellationToken ct = default) =>
                throw new NotSupportedException();
            public void Stop(AudioHandle handle, float fadeOutSeconds = 0f) => throw new NotSupportedException();
            public void StopBus(AudioBus bus, float fadeOutSeconds = 0f) => throw new NotSupportedException();
            public void StopAll() => throw new NotSupportedException();
            public void SetBusVolume(AudioBus bus, float volume) => throw new NotSupportedException();
            public float GetBusVolume(AudioBus bus) => throw new NotSupportedException();
            public void SetBusMuted(AudioBus bus, bool muted) => throw new NotSupportedException();
            public bool IsBusMuted(AudioBus bus) => throw new NotSupportedException();
            public void Dispose() { }
        }

        private sealed class RecordingLogger : ILogger
        {
            internal readonly List<Exception> Errors = new();
            internal readonly TaskCompletionSource<Exception> FirstError = new();
            public bool IsEnabled(LogLevel level) => true;
            public void Write(LogLevel level, string message, Exception exception = null)
            {
                Errors.Add(exception);
                FirstError.TrySetResult(exception);
            }
        }

        private sealed class ViewBackend : IUiViewBackend, IUiViewInstance
        {
            public object ViewRoot => this;
            public ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct) => new(this);
            public void DestroyView(IUiViewInstance view) { }
            public void SetGlobalInputBlocked(bool blocked) { }
            public void SetLayerAndOrder(UiLayer layer, int order) { }
            public void SetVisible(bool visible, bool occluded) { }
            public void SetInteractable(bool interactable) { }
            public ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct) => default;
        }
    }
}
