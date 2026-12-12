using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Audio.Core;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Audio.Unity;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Clock;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using LiteFramework.UI.Ugui;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace LiteFramework.Audio.UiBridge.Tests
{
    /// <summary>验证实际窗口导航和点击事件能播放相应音源。</summary>
    public sealed class UiAudioPlayModeTests
    {
        [UnityTest]
        public IEnumerator OpeningClickingAndClosingPlayTheirConfiguredCues()
        {
            var canvasObject = new GameObject("音效测试画布", typeof(Canvas));
            var template = new GameObject("窗口模板", typeof(RectTransform));
            var button = new GameObject("静态子按钮", typeof(RectTransform), typeof(Button), typeof(UguiClickCue));
            button.transform.SetParent(template.transform, false);
            button.SetActive(false);
            typeof(UguiClickCue).GetField("_cueId", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(button.GetComponent<UguiClickCue>(), "click");

            var clips = new Dictionary<AssetKey, UnityEngine.Object>
            {
                [new AssetKey("window")] = template,
                [new AssetKey("open")] = AudioClip.Create("打开音效", 44100, 1, 44100, false),
                [new AssetKey("click")] = AudioClip.Create("点击音效", 44100, 1, 44100, false),
                [new AssetKey("close")] = AudioClip.Create("关闭音效", 44100, 1, 44100, false)
            };
            var assets = new TestAssets(clips);
            try
            {
                using var backend = new UnityAudioBackend(assets);
                var cues = new AudioCueRegistry();
                foreach (string cue in new[] { "open", "click", "close" })
                    cues.Register(new AudioCueDescriptor(cue, new AssetKey(cue), AudioBus.Ui, loop: true));
                using var audio = new AudioService(cues, backend, new SystemTimeProvider());
                Canvas canvas = canvasObject.GetComponent<Canvas>();
                using var viewBackend = new UguiViewBackend(assets, canvas, feedbackSink: new UiAudioFeedbackSink(audio));
                var windows = new UiWindowRegistry();
                windows.Register(new UiWindowDescriptor("dialog", new AssetKey("window"), openCue: "open", closeCue: "close"));
                using var ui = new UiService(windows, viewBackend, lifecycleHooks: new[] { new UiAudioLifecycleHook(audio) });
                Transform pool = GameObject.Find("[Audio]").transform.Find("Ui");

                UiWindowHandle handle = ui.OpenAsync("dialog").GetAwaiter().GetResult();
                yield return null;
                AssertPlaying(pool, clips[new AssetKey("open")]);
                UguiClickCue click = canvasObject.GetComponentInChildren<UguiClickCue>(true);
                Assert.That(click, Is.Not.Null);
                Assert.That(click.gameObject.activeSelf, Is.False);
                click.gameObject.SetActive(true);
                ExecuteEvents.Execute<IPointerClickHandler>(click.gameObject, new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left
                }, ExecuteEvents.pointerClickHandler);
                yield return null;
                AssertPlaying(pool, clips[new AssetKey("click")]);

                Assert.That(ui.CloseAsync(handle).GetAwaiter().GetResult(), Is.True);
                yield return null;
                AssertPlaying(pool, clips[new AssetKey("close")]);
            }
            finally
            {
                foreach (UnityEngine.Object asset in clips.Values) UnityEngine.Object.Destroy(asset);
                UnityEngine.Object.Destroy(canvasObject);
            }
        }

        private static void AssertPlaying(Transform pool, UnityEngine.Object clip)
        {
            Assert.That(Array.Exists(pool.GetComponentsInChildren<AudioSource>(),
                source => source.clip == clip && source.isPlaying), Is.True, clip.name);
        }

        private sealed class TestAssets : IAssetService
        {
            private readonly Dictionary<AssetKey, UnityEngine.Object> _assets;
            internal TestAssets(Dictionary<AssetKey, UnityEngine.Object> assets) => _assets = assets;

            public ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class =>
                new(new AssetLease<T>((T)(object)_assets[key]));

            public ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default)
                where T : class => throw new NotSupportedException();
            public void ReleaseAll() => throw new NotSupportedException();
        }
    }
}
