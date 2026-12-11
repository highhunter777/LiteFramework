# LiteFramework 音频插件与 UI 音效桥接设计方案（`audio.core` + `audio.unity`）

## 1. 设计目标与包分层

音频体系沿用 LiteFramework 的**纯 C# 内核 + 可插拔后端**分层，并与 UI 体系通过 `ui.core` 已预留的扩展点零耦合对接：

1. **调度内核**：`com.liteframework.audio.core`（**纯 C#，`noEngineReferences: true`**，仅依赖 `com.liteframework.core`）。负责 Cue 注册、总线音量/静音计算、冷却节流、并发上限、优先级抢占、同源重触发、BGM 交叉淡切调度与设置联动。
2. **Unity 后端与 UI 桥接**：`com.liteframework.audio.unity`（依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.liteframework.audio.core`）。负责通过 L0 `IAssetService` 托管 `AudioClip` 租约、维护各总线 `AudioSource` 声道池、可选 `AudioMixerGroup` 绑定、2D/3D 空间化与非缩放时间淡变；并通过独立条件编译子程序集（`versionDefines` 检测 `com.liteframework.ui.core`）提供 UI 窗口/按钮音效桥接适配器。
3. **未来扩展性**：后端抽象为 `IAudioBackend` / `IAudioVoice`，后续可零改动替换或并存 `com.liteframework.audio.fmod` / `com.liteframework.audio.wwise`。

## 2. 包详细设计

### 2.1 `com.liteframework.audio.core`
- **程序集**：`LiteFramework.Audio.Core`（`noEngineReferences: true`，仅引用 `LiteFramework.Core`）
- **命名空间**：`LiteFramework.Audio.Core` / `LiteFramework.Audio.Core.Contracts`
- **核心契约与类型**：
  - `AudioBus`：`Master`、`Bgm`、`Sfx`、`Ui`、`Voice`。
  - `AudioPosition`：纯 C# 不可变三维坐标结构体（`float X, Y, Z`）。
  - `AudioCueDescriptor`：不可变描述符，包含 `CueId`、`AssetAddress`、`Bus`（禁止设为 `Master`）、`Volume`（0..1，默认 1）、`PitchMin` / `PitchMax`（默认 1..1）、`Loop`、`Priority`、`CooldownSeconds`、`MaxConcurrent`（0 表示不限）。
  - `AudioHandle`：不可变句柄结构体（`int Id`、`bool IsValid`），单调递增永不复用；对失效句柄调用 `Stop` 静默忽略。
  - `AudioPlayOptions`：播放期覆盖参数（`VolumeScale = 1f`、`PitchOverride`、`FadeInSeconds`、`SpatialBlend`、`Position`、`VoiceKey`）。
  - `AudioErrorCodes`：`CueNotRegistered`、`InvalidClip`。
  - `IAudioCueRegistry` / `AudioCueRegistry`：按 `CueId` 注册、批量注册、查询与覆盖校验。
  - `IAudioVoice`：单个声道抽象（`bool IsPlaying`、`void ConfigureAndPlay(...)`、`void SetEffectiveVolume(float)`、`void Stop()`、`ValueTask FadeVolumeAsync(float fromScale, float toScale, float durationSeconds, CancellationToken ct)`）。
  - `IAudioBackend`：后端抽象（`ValueTask<object> LoadClipAsync(string assetAddress, CancellationToken ct)`、`IReadOnlyList<IAudioVoice> GetVoices(AudioBus bus)`、`void ReleaseClipCache()`）。
  - `IAudioService` / `AudioService`：
    - `ValueTask<AudioHandle> PlayAsync(string cueId, AudioPlayOptions options = default, CancellationToken ct = default)`
    - `ValueTask<AudioHandle> PlayBgmAsync(string cueId, float crossfadeSeconds = 0.5f, CancellationToken ct = default)`（同曲目在播时幂等返回当前句柄；切换曲目时旧 BGM 淡出、新 BGM 淡入）
    - `void Stop(AudioHandle handle, float fadeOutSeconds = 0f)`
    - `void StopBus(AudioBus bus, float fadeOutSeconds = 0f)`
    - `void StopAll()`
    - `void SetBusVolume(AudioBus bus, float volume)` / `float GetBusVolume(AudioBus bus)`（`Master` 与各分轨乘法叠算，互不覆盖原始值）
    - `void SetBusMuted(AudioBus bus, bool muted)` / `bool IsBusMuted(AudioBus bus)`（`Master` 静音时全部有效音量为 0）
    - 内置机制：基于 L0 `ITimeProvider` 的 Cue 冷却节流（可纯 C# 单测）、同 Cue 并发上限控制、组内空闲轮转 + 优先级抢占、同源 `(Bus, VoiceKey)` 重触发、音高区间随机化（可注入随机源以便单测）。
  - `AudioSettingsBinder`：可选桥接 L0 `ISettingService`，按约定键同步并持久化 `Master / Bgm / Sfx / Ui / Voice` 的音量与静音状态。

### 2.2 `com.liteframework.audio.unity`
- **主程序集**：`LiteFramework.Audio.Unity`（引用 `LiteFramework.Core`、`LiteFramework.Unity`、`LiteFramework.Audio.Core`）
  - `UnityAudioBackendOptions`：配置各总线声道数（默认 `Bgm = 2`、`Sfx = 8`、`Ui = 4`、`Voice = 2`）及可选 `Dictionary<AudioBus, AudioMixerGroup>` 映射。
  - `UnityAudioBackend`：
    - 创建 `[Audio]` 根节点（PlayMode 下 `DontDestroyOnLoad`）及各总线子节点与 `AudioSource` 池（绑定可选 `AudioMixerGroup`）。
    - 通过 L0 `IAssetService.LoadAsync<AudioClip>` 按资源地址加载并缓存 `AssetLease<AudioClip>`，`ReleaseClipCache()` 与 `Dispose()` 时全量归还租约。
    - `UnityAudioVoice`：复用 `AudioSource` 时统一复位 `clip`、`loop`、`pitch`、`mute`、`spatialBlend`、3D 位置与衰减参数；使用非缩放时间（`Time.unscaledDeltaTime`）驱动淡入淡出，淡出结束自动停止。
- **UI 音效桥接子程序集**：`LiteFramework.Audio.UiBridge`（位于 `Runtime/UiBridge/`，通过 `versionDefines` 检测 `com.liteframework.ui.core` 定义 `LITEFRAMEWORK_UI_CORE` 并配置 `defineConstraints`，引用 `LiteFramework.Core`、`LiteFramework.Audio.Core`、`LiteFramework.UI.Core`，设置 `noEngineReferences: true`）
  - `UiAudioLifecycleHook`（实现 `IUiLifecycleHook`）：窗口 `OnBeforeOpen` / `OnBeforeClose` 时，若 `context.Descriptor.OpenCue` / `CloseCue` 非空，自动触发 `IAudioService.PlayAsync(cueId)`（fire-and-forget 并通过可选 `ILogger` 记录异常，不阻塞窗口打开/关闭）。
  - `UiAudioFeedbackSink`（实现 `IUiFeedbackSink`）：接收 `UguiClickCue` 发来的 `cueId` 并转发给 `IAudioService.PlayAsync(cueId)`（同样捕获并记录异常，不向外抛未观察异常）。
- **同步完善 `com.liteframework.ui.ugui`（保持零音频包依赖）**：
  - `UguiViewBackend` 构造函数新增可选参数 `IUiFeedbackSink feedbackSink = null`；创建窗口实例后，若 `feedbackSink != null`，自动遍历子节点上的全部 `UguiClickCue`（含未激活子节点）并调用 `Initialize(feedbackSink)`，让 Prefab 上的按钮音效开箱即用。

## 3. `PackageArchitectureValidator` 边界规则

- `com.liteframework.audio.core`：运行时必须 `noEngineReferences: true`，仅允许依赖 `com.liteframework.core`。
- `com.liteframework.audio.unity`：主运行时仅允许依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.liteframework.audio.core` 与 Unity 内置模块；UI 桥接子程序集 `LiteFramework.Audio.UiBridge` 必须 `noEngineReferences: true`，仅允许依赖 `LiteFramework.Core`、`LiteFramework.Audio.Core`、`LiteFramework.UI.Core`。
- L0（`core`、`unity`）与 `com.liteframework.ui.*` 严禁反向依赖任何 `com.liteframework.audio.*` 包。

## 4. 验收标准

- Unity 编译 0 错误。
- EditMode 全量单测通过（覆盖 `AudioService` 全部调度逻辑、冷却节流、并发上限、优先级抢占、同源重触发、BGM 交叉淡切、总线音量/静音叠加、`AudioSettingsBinder`、`UiAudioLifecycleHook` 与 `UiAudioFeedbackSink`）。
- PlayMode 全量测试通过（覆盖 `UnityAudioBackend` 真实 `AudioClip` 播放/停止/淡变/3D 定位，以及 `UiService` + `UguiViewBackend` + `UguiClickCue` + `UiAudioLifecycleHook` + `UiAudioFeedbackSink` 端到端 UI 音效联动）。
- `Validate Packages` 0 错误 0 警告。
- 所有框架 `.cs` 文件严格遵守中文 XML 文档注释规范。
