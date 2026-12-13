# L1 Audio API

[返回 API 总览](README.md) · [Audio Core](#audio-core) · [Unity 后端](#unity-后端) · [UI 桥接](#ui-桥接) · [设置持久化](#设置持久化)

## Audio Core

`com.liteframework.audio` 的 `Runtime/Core/` 提供 Audio Core，实现位于 `LiteFramework.Audio.Core`，契约和数据类型位于 `LiteFramework.Audio.Core.Contracts`。程序集 `LiteFramework.Audio.Core` 设置 `noEngineReferences: true`，只依赖 `LiteFramework.Core`。

| Cue 配置 | 默认值 | 含义 |
| --- | --- | --- |
| `cueId`、`assetKey`、`bus` | 必填 | 业务播放键、资源地址、播放总线。`Master` 是全局混音控制，不承载 Cue。 |
| `volume` | `1f` | Cue 基础音量，范围 `[0, 1]`。 |
| `pitchMin`、`pitchMax` | `1f`、`1f` | Cue 随机音高区间，最小值不能超过最大值。 |
| `loop`、`priority` | `false`、`0` | 是否循环及调度优先级。 |
| `cooldownSeconds`、`maxConcurrent` | `0f`、`0` | 同 Cue 的重播冷却及最大并发数，零表示不限制。 |

| 单次播放选项 | 默认值 | 含义 |
| --- | --- | --- |
| `volumeScale` | `1f` | 乘到 Cue 音量上，`default(AudioPlayOptions)` 同样为 `1f`。 |
| `pitchOverride` | `null` | 指定时覆盖 Cue 的随机音高。 |
| `fadeInSeconds` | `0f` | 淡入时长。 |
| `spatialBlend`、`position` | `0f`、`default` | 二维到三维的混合比例及播放位置。 |
| `voiceKey` | `null` | 设置后允许在同一总线重触发同键声道。 |

`PlayAsync` 接收已注册的 Cue ID。`PlayBgmAsync` 要求 Cue 属于 `Bgm`，默认交叉淡变 `0.5f`，当前同 Cue 仍在播放时可返回现有句柄。`AudioHandle.IsValid` 用于检查是否分配到播放，句柄有效性只表示 ID 已分配。声道耗尽时按优先级选择可抢占槽位，冷却、同 Cue 并发限制和无可用声道都可能返回默认句柄。总线及 `Master` 的音量乘入有效音量，任何一端静音都令有效音量为零。`StopBus(AudioBus.Master)` 影响所有播放总线。

| 日志错误码 | 行为 |
| --- | --- |
| `AudioErrorCodes.CueNotRegistered`（`audio.cue-not-registered`） | 非空 Cue ID 未登记时记录警告并返回无效句柄。 |
| `AudioErrorCodes.InvalidClip`（`audio.invalid-clip`） | Clip 为空，或加载抛出资源缺失、无效 Clip 错误时记录警告并返回无效句柄。 |

警告通过传入的 `ILogger` 记录。非法参数和已释放服务抛出标准异常，取消和其他底层异常会传给调用方。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`AudioCueRegistry`](../../Packages/com.liteframework.audio/Runtime/Core/AudioCueRegistry.cs) | 在内存中注册 Cue，默认拒绝覆盖已存在的键。 |
| [`AudioService`](../../Packages/com.liteframework.audio/Runtime/Core/AudioService.cs) | 分配声道、混音、停止与交叉淡变。构造时可注入时钟、日志和随机源。 |
| [`AudioSettingsBinder`](../../Packages/com.liteframework.audio/Runtime/Core/AudioSettingsBinder.cs) | 双向绑定设置项与总线的音量、静音状态。 |
| [`AudioBus`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/AudioBus.cs) | Master 全局总线和 Bgm、Sfx、Ui、Voice 播放总线。 |
| [`AudioCueDescriptor`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/AudioCueDescriptor.cs) | 资源、总线、音量、音高、循环和调度规则。 |
| [`AudioErrorCodes`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/AudioErrorCodes.cs) | 可识别的音频内容失败标识。 |
| [`AudioHandle`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/AudioHandle.cs) | 播放 ID，可传给 Stop。 |
| [`AudioPlayOptions`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/AudioPlayOptions.cs) | 单次播放的混音、淡入、空间化与重触发选项。 |
| [`AudioPosition`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/AudioPosition.cs) | 独立于 Unity 的三维坐标。 |
| [`IAudioBackend`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/IAudioBackend.cs) | 加载 Clip、获取声道列表以及释放 Clip 缓存。 |
| [`IAudioCueRegistry`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/IAudioCueRegistry.cs) | 注册和查询 Cue。 |
| [`IAudioService`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/IAudioService.cs) | 播放、停止和修改总线的服务契约。 |
| [`IAudioVoice`](../../Packages/com.liteframework.audio/Runtime/Core/Contracts/IAudioVoice.cs) | 配置、播放、调整有效音量、停止及淡变的声道契约。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class AudioCueRegistry : IAudioCueRegistry
    public void Register(AudioCueDescriptor cue, bool overwrite = false)
    public void RegisterRange(IEnumerable<AudioCueDescriptor> cues, bool overwrite = false)
    public bool TryGet(string cueId, out AudioCueDescriptor cue)

public sealed class AudioService : IAudioService
    public AudioService(IAudioCueRegistry registry, IAudioBackend backend, ITimeProvider time, ILogger logger = null, Func<double> random = null)
    public ValueTask<AudioHandle> PlayAsync(string cueId, AudioPlayOptions options = default, CancellationToken ct = default)
    public ValueTask<AudioHandle> PlayBgmAsync(string cueId, float crossfadeSeconds = 0.5f, CancellationToken ct = default)
    public void Stop(AudioHandle handle, float fadeOutSeconds = 0f)
    public void StopBus(AudioBus bus, float fadeOutSeconds = 0f)
    public void StopAll()
    public void SetBusVolume(AudioBus bus, float volume)
    public float GetBusVolume(AudioBus bus)
    public void SetBusMuted(AudioBus bus, bool muted)
    public bool IsBusMuted(AudioBus bus)
    public void Dispose()

public sealed class AudioSettingsBinder : IDisposable
    public AudioSettingsBinder(AudioService audio, ISettingService settings, ILogger logger = null)
    public void Save()
    public Task SaveAsync(CancellationToken ct = default)
    public void Dispose()

public enum AudioBus
    Master, Bgm, Sfx, Ui, Voice

public sealed class AudioCueDescriptor
    public AudioCueDescriptor(string cueId, AssetKey assetKey, AudioBus bus, float volume = 1f, float pitchMin = 1f, float pitchMax = 1f, bool loop = false, int priority = 0, float cooldownSeconds = 0f, int maxConcurrent = 0)
    public string CueId { get; }
    public AssetKey AssetKey { get; }
    public AudioBus Bus { get; }
    public float Volume { get; }
    public float PitchMin { get; }
    public float PitchMax { get; }
    public bool Loop { get; }
    public int Priority { get; }
    public float CooldownSeconds { get; }
    public int MaxConcurrent { get; }

public static class AudioErrorCodes
    public static readonly ErrorCode CueNotRegistered = new("audio.cue-not-registered")
    public static readonly ErrorCode InvalidClip = new("audio.invalid-clip")

public readonly struct AudioHandle
    public int Id { get; }
    public bool IsValid { get; }

public readonly struct AudioPlayOptions
    public AudioPlayOptions(float volumeScale = 1f, float? pitchOverride = null, float fadeInSeconds = 0f, float spatialBlend = 0f, AudioPosition position = default, string voiceKey = null)
    public float VolumeScale { get; }
    public float? PitchOverride { get; }
    public float FadeInSeconds { get; }
    public float SpatialBlend { get; }
    public AudioPosition Position { get; }
    public string VoiceKey { get; }

public readonly struct AudioPosition
    public AudioPosition(float x, float y, float z)
    public float X { get; }
    public float Y { get; }
    public float Z { get; }

public interface IAudioBackend
    ValueTask<object> LoadClipAsync(AssetKey assetKey, CancellationToken ct)
    IReadOnlyList<IAudioVoice> GetVoices(AudioBus bus)
    void ReleaseClipCache()

public interface IAudioCueRegistry
    void Register(AudioCueDescriptor cue, bool overwrite = false)
    void RegisterRange(IEnumerable<AudioCueDescriptor> cues, bool overwrite = false)
    bool TryGet(string cueId, out AudioCueDescriptor cue)

public interface IAudioService : IDisposable
    ValueTask<AudioHandle> PlayAsync(string cueId, AudioPlayOptions options = default, CancellationToken ct = default)
    ValueTask<AudioHandle> PlayBgmAsync(string cueId, float crossfadeSeconds = 0.5f, CancellationToken ct = default)
    void Stop(AudioHandle handle, float fadeOutSeconds = 0f)
    void StopBus(AudioBus bus, float fadeOutSeconds = 0f)
    void StopAll()
    void SetBusVolume(AudioBus bus, float volume)
    float GetBusVolume(AudioBus bus)
    void SetBusMuted(AudioBus bus, bool muted)
    bool IsBusMuted(AudioBus bus)

public interface IAudioVoice
    bool IsPlaying { get; }
    float FadeScale { get; }
    void ConfigureAndPlay(object clip, AudioCueDescriptor cue, AudioPlayOptions options, float pitch, float effectiveVolume, float initialScale)
    void SetEffectiveVolume(float volume)
    void Stop()
    ValueTask FadeVolumeAsync(float fromScale, float toScale, float durationSeconds, CancellationToken ct)
```

</details>

## Unity 后端

`com.liteframework.audio` 的 `Runtime/Unity/` 提供 Unity 后端，程序集和命名空间均为 `LiteFramework.Audio.Unity`。`UnityAudioBackend` 在 Unity 主线程创建 `[Audio]` 根对象和各播放总线的 `AudioSource` 池。Play Mode 中根对象跨场景保留，释放后端时销毁。`MixerGroups` 可按总线分配 `AudioMixerGroup`，默认空。默认声道容量为 `Bgm = 2`、`Sfx = 8`、`Ui = 4`、`Voice = 2`。

通过 `IAssetService.LoadAsync<AudioClip>` 按地址懒加载并缓存租约。`ReleaseClipCache` 会先停止后端声道，再归还缓存租约，`UnityAudioVoice` 的淡变使用非缩放时间。由应用按 `UnityAudioBackend`、`AudioService` 的顺序登记到作用域，关停时先释放服务并清空缓存，再销毁后端。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`UnityAudioBackend`](../../Packages/com.liteframework.audio/Runtime/Unity/UnityAudioBackend.cs) | 基于资源服务的 Clip 租约缓存与 AudioSource 池。 |
| [`UnityAudioBackendOptions`](../../Packages/com.liteframework.audio/Runtime/Unity/UnityAudioBackendOptions.cs) | 四个播放总线的池容量及可选 Mixer 组。 |
| [`UnityAudioVoice`](../../Packages/com.liteframework.audio/Runtime/Unity/UnityAudioVoice.cs) | 通过 AudioSource 实现播放、音量与淡变。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class UnityAudioBackend : IAudioBackend, IDisposable
    public UnityAudioBackend(IAssetService assets, UnityAudioBackendOptions options = null)
    public async ValueTask<object> LoadClipAsync(AssetKey assetKey, CancellationToken ct)
    public IReadOnlyList<IAudioVoice> GetVoices(AudioBus bus)
    public void ReleaseClipCache()
    public void Dispose()

public sealed class UnityAudioBackendOptions
    public int BgmVoices { get; set; } = 2
    public int SfxVoices { get; set; } = 8
    public int UiVoices { get; set; } = 4
    public int VoiceVoices { get; set; } = 2
    public Dictionary<AudioBus, AudioMixerGroup> MixerGroups { get; } = new()

public sealed class UnityAudioVoice : IAudioVoice
    public UnityAudioVoice(AudioSource source)
    public bool IsPlaying { get; }
    public float FadeScale { get; private set; } = 1f
    public void ConfigureAndPlay(object clip, AudioCueDescriptor cue, AudioPlayOptions options, float pitch, float effectiveVolume, float initialScale)
    public void SetEffectiveVolume(float volume)
    public void Stop()
    public async ValueTask FadeVolumeAsync(float fromScale, float toScale, float durationSeconds, CancellationToken ct)
```

</details>

## UI 桥接

程序集和命名空间均为 `LiteFramework.Audio.UiBridge`，位于 `com.liteframework.audio` 的 `Runtime/UiBridge/`。检测到 `com.liteframework.ui` 时以 `LITEFRAMEWORK_UI_CORE` 条件编译。桥接程序集为纯 C#，按钮组件由 `LiteFramework.UI.Ugui` 提供。

| 场景 | 接入 |
| --- | --- |
| 窗口开关音 | 在 `UiWindowDescriptor` 填写 `openCue` 和 `closeCue`，把 `UiAudioLifecycleHook` 加入 `UiService.lifecycleHooks`。在 `OnBeforeOpen`、`OnBeforeClose` 触发播放，两个 After 钩子为空操作。 |
| 按钮点击音 | 在 Prefab 控件上挂 `UguiClickCue` 并填写序列化字段 `_cueId`。组件要求同对象上有 `Selectable`，处于不可交互状态时跳过播放。把 `UiAudioFeedbackSink` 传给 `UguiViewBackend.feedbackSink`，后端在创建视图时注入。已有组件也可用 `Initialize(IUiFeedbackSink sink)` 显式注入。 |

桥接按 Cue ID 异步发起播放，跳过空白 ID，播放异常可记录到可选日志。转场和窗口导航无需等待音频加载或播放结束。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`UiAudioFeedbackSink`](../../Packages/com.liteframework.audio/Runtime/UiBridge/UiAudioFeedbackSink.cs) | 将控件反馈键转发到 IAudioService。 |
| [`UiAudioLifecycleHook`](../../Packages/com.liteframework.audio/Runtime/UiBridge/UiAudioLifecycleHook.cs) | 打开或关闭窗口前发送描述符配置的 Cue。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class UiAudioFeedbackSink : IUiFeedbackSink
    public UiAudioFeedbackSink(IAudioService audio, ILogger logger = null)
    public void PlayCue(string cueId)

public sealed class UiAudioLifecycleHook : IUiLifecycleHook
    public UiAudioLifecycleHook(IAudioService audio, ILogger logger = null)
    public ValueTask OnBeforeOpen(UiWindowContext context, CancellationToken ct)
    public ValueTask OnAfterOpen(UiWindowContext context, CancellationToken ct)
    public ValueTask OnBeforeClose(UiWindowContext context, CancellationToken ct)
    public ValueTask OnAfterClose(UiWindowContext context, CancellationToken ct)
```

</details>

```csharp
using LiteFramework.Audio.Core;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Audio.UiBridge;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Scope;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using LiteFramework.UI.Ugui;
using UnityEngine;

public static class AudioUiExample
{
    public static UiService Create(LifetimeScope scope, IAssetService assets, Canvas canvas,
        AudioCueRegistry cues, IAudioService audio)
    {
        cues.Register(new AudioCueDescriptor("panel.open", new AssetKey("Audio/Open"), AudioBus.Ui));
        cues.Register(new AudioCueDescriptor("panel.close", new AssetKey("Audio/Close"), AudioBus.Ui));
        cues.Register(new AudioCueDescriptor("button.click", new AssetKey("Audio/Click"), AudioBus.Ui));

        var registry = new UiWindowRegistry();
        registry.Register(new UiWindowDescriptor("panel", new AssetKey("UI/Panel"),
            openCue: "panel.open", closeCue: "panel.close"));
        var backend = scope.Register(new UguiViewBackend(assets, canvas,
            feedbackSink: new UiAudioFeedbackSink(audio)));
        return scope.Register(new UiService(registry, backend,
            lifecycleHooks: new IUiLifecycleHook[] { new UiAudioLifecycleHook(audio) }));
    }
}
```

示例假定 `audio` 使用传入的 `cues` 作为注册表。Panel Prefab 按钮上的 `UguiClickCue` 设为 `button.click`，Cue 地址按资源后端的实际配置填写。

## 设置持久化

`AudioSettingsBinder` 接收具体 `AudioService` 与 `ISettingService`。键为 `audio.<bus>.volume`（`float`，默认 `1f`）和 `audio.<bus>.muted`（`bool`，默认 `false`），`<bus>` 取 `master`、`bgm`、`sfx`、`ui`、`voice`。绑定时应用设置中的值，绑定后双向同步。无效音量记录警告并应用 `1f`。`Save` / `SaveAsync` 转发到设置服务的按需保存，`Dispose` 解除订阅。

```csharp
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Audio.Core;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Settings;

public static class AudioSettingsExample
{
    public static async Task SetMusicVolumeAsync(AudioService audio,
        ISettingService settings, float volume, CancellationToken ct)
    {
        await settings.LoadAsync(ct);
        using var binder = new AudioSettingsBinder(audio, settings);
        audio.SetBusVolume(AudioBus.Bgm, volume);
        await binder.SaveAsync(ct);
    }
}
```
