# LiteFramework API

本索引覆盖当前仓库已落盘的 22 个 `com.liteframework.*` 框架包和 5 个第三方底座包。框架包版本均为 `0.1.0`，清单的 Unity 基线为 `2022.3`。项目使用 `2022.3.55f1c1`。

## 架构

三层装配拓扑为 **Core → Unity 宿主 → 可选能力包**，业务 App 在组合根选择能力。箭头表示装配顺序，运行时引用从使用方指向依赖。L0 是固定底座，L1 提供基础设施和平台适配，L2 提供可选 UI、联机架构和相关能力，L3 为玩法能力及实验毕业后的包预留。当前落盘包分布在 L0、L1、L2，L3 暂无包。

- **L0** 提供纯 C# Core 和 Unity 宿主。Core 的 `references` 为空，Unity 运行时只引用 Core 和 Unity 内置程序集。
- **L1** 提供 YooAsset 资源、HybridCLR 热更、Audio、本地化、通用配置快照与 Luban 表、UniTask 桥接、Newtonsoft 序列化与存档、输入和指针锁定、对象池、实体表现及 VFX。热更通过 `IAssetService` 获取资源，YooAsset 和 HybridCLR 适配包可独立使用。本地化 Core 可纯 C# 使用，Unity 适配包连接资源服务和 TMP。Luban 容器实现配置快照服务，通过字节加载器构建、校验并原子发布表集合。异步包连接 Task/ValueTask、UniTask、Unity 帧等待和资源租约。序列化包提供 Unity 数值转换器、版本迁移及带备份的原子文件存档。输入 Core 管理上下文、拦截、改键及指针解锁租约，Input System 适配包驱动动作和 Unity 光标并可桥接 UI。实体 Core 管理句柄与分组，Unity 适配包复用预制体视图并持有相应资源租约，VFX 包以对象池播放和回收粒子特效。
- **L2** 提供 UI Core、UGUI、MVP、MVVM 和 DOTween。MVP 与 MVVM 分别依赖 UI Core，应用按窗口控制器需求选择。DOTween 转场以工厂注入 UGUI。

[查看架构与包分层约定](../ARCHITECTURE_PLAN.md)

## 包清单

表中的内部包依赖省略公共前缀 `com.liteframework.`，依赖信息取自各 `package.json`。`noEngineReferences` 取自对应 `.asmdef`。

| 层级 | 包 | 运行时程序集 | 直接包依赖 | `noEngineReferences` |
| --- | --- | --- | --- | --- |
| L0 | [`com.liteframework.core`](../../Packages/com.liteframework.core/package.json) | `LiteFramework.Core` | 无 | `true` |
| L0 | [`com.liteframework.unity`](../../Packages/com.liteframework.unity/package.json) | `LiteFramework.Unity` | `core` | `false` |
| L1 | [`com.liteframework.asset.yooasset`](../../Packages/com.liteframework.asset.yooasset/package.json) | `LiteFramework.Asset.YooAsset` | `core`、`unity`、`com.tuyoogame.yooasset@3.0.5` | 未设置 |
| L1 | [`com.liteframework.hotupdate.hybridclr`](../../Packages/com.liteframework.hotupdate.hybridclr/package.json) | `LiteFramework.HotUpdate.HybridClr` | `core`、`unity`、`com.code-philosophy.hybridclr@9.0.3` | 未设置 |
| L1 | [`com.liteframework.audio.core`](../../Packages/com.liteframework.audio.core/package.json) | `LiteFramework.Audio.Core` | `core` | `true` |
| L1 | [`com.liteframework.audio.unity`](../../Packages/com.liteframework.audio.unity/package.json) | `LiteFramework.Audio.Unity`、`LiteFramework.Audio.UiBridge`（条件） | `core`、`unity`、`audio.core` | 主程序集未设置，桥接为 `true` |
| L1 | [`com.liteframework.localization.core`](../../Packages/com.liteframework.localization.core/package.json) | `LiteFramework.Localization.Core` | `core` | `true` |
| L1 | [`com.liteframework.localization.unity`](../../Packages/com.liteframework.localization.unity/package.json) | `LiteFramework.Localization.Unity` | `core`、`unity`、`localization.core` | 未设置 |
| L1 | [`com.liteframework.config.core`](../../Packages/com.liteframework.config.core/package.json) | `LiteFramework.Config.Core` | `core` | `true` |
| L1 | [`com.liteframework.config.luban`](../../Packages/com.liteframework.config.luban/package.json) | `LiteFramework.Config.Luban` | `core`、`unity`、`com.code-philosophy.luban@1.2.0` | 未设置 |
| L1 | [`com.liteframework.async.unitask`](../../Packages/com.liteframework.async.unitask/package.json) | `LiteFramework.Async.UniTask`、`LiteFramework.Async.UniTask.UiBridge`（条件） | `core`、`com.cysharp.unitask`；桥接另依赖 `ui.core` | 主程序集未设置，桥接为 `true` |
| L1 | [`com.liteframework.serialization.newtonsoft`](../../Packages/com.liteframework.serialization.newtonsoft/package.json) | `LiteFramework.Serialization.Newtonsoft` | `core`、`com.unity.nuget.newtonsoft-json@3.2.1` | 未设置 |
| L1 | [`com.liteframework.input.core`](../../Packages/com.liteframework.input.core/package.json) | `LiteFramework.Input.Core` | `core` | `true` |
| L1 | [`com.liteframework.input.inputsystem`](../../Packages/com.liteframework.input.inputsystem/package.json) | `LiteFramework.Input.InputSystem`、`LiteFramework.Input.UiBridge`（条件） | `core`、`unity`、`input.core`、`com.unity.inputsystem@1.11.2` | 两者均未设置 |
| L1 | [`com.liteframework.entity.core`](../../Packages/com.liteframework.entity.core/package.json) | `LiteFramework.Entity.Core` | `core` | `true` |
| L1 | [`com.liteframework.entity.unity`](../../Packages/com.liteframework.entity.unity/package.json) | `LiteFramework.Entity.Unity` | `core`、`unity`、`entity.core` | 未设置 |
| L1 | [`com.liteframework.vfx.unity`](../../Packages/com.liteframework.vfx.unity/package.json) | `LiteFramework.Vfx.Unity` | `core`、`unity`、`entity.unity` | 未设置 |
| L2 | [`com.liteframework.ui.core`](../../Packages/com.liteframework.ui.core/package.json) | `LiteFramework.UI.Core` | `core` | `true` |
| L2 | [`com.liteframework.ui.ugui`](../../Packages/com.liteframework.ui.ugui/package.json) | `LiteFramework.UI.Ugui` | `core`、`unity`、`ui.core`、`com.unity.ugui@1.0.0`、`com.unity.textmeshpro@3.0.7` | 未设置 |
| L2 | [`com.liteframework.ui.mvp`](../../Packages/com.liteframework.ui.mvp/package.json) | `LiteFramework.UI.Mvp` | `core`、`ui.core` | `true` |
| L2 | [`com.liteframework.ui.mvvm`](../../Packages/com.liteframework.ui.mvvm/package.json) | `LiteFramework.UI.Mvvm` | `core`、`ui.core` | `true` |
| L2 | [`com.liteframework.tween.dotween`](../../Packages/com.liteframework.tween.dotween/package.json) | `LiteFramework.Tween.Dotween` | `core`、`unity`、`ui.core`、`com.demigiant.dotween@1.0.0`、`com.unity.ugui@1.0.0` | 未设置 |

未设置 `noEngineReferences` 的程序集使用 Unity 默认引擎引用行为。仓库随项目提供的 5 个第三方底座包为 YooAsset、HybridCLR、DOTween、Luban 和 UniTask。第三方程序集还包括 `UnityEngine.UI`、`Unity.TextMeshPro`、`Unity.InputSystem` 和 Newtonsoft JSON。DOTween 适配器还显式引用预编译的 `DOTween.dll`。

| 额外程序集 | 条件或平台 | 直接程序集引用 | `noEngineReferences` |
| --- | --- | --- | --- |
| [`LiteFramework.Unity.Editor`](../../Packages/com.liteframework.unity/Editor/LiteFramework.Unity.Editor.asmdef) | Editor | `references: []` | `false` |
| [`LiteFramework.HotUpdate.HybridClr.Editor`](../../Packages/com.liteframework.hotupdate.hybridclr/Editor/LiteFramework.HotUpdate.HybridClr.Editor.asmdef) | Editor | `LiteFramework.HotUpdate.HybridClr`、`HybridCLR.Editor` | 未设置 |
| [`LiteFramework.UI.Ugui.Editor`](../../Packages/com.liteframework.ui.ugui/Editor/LiteFramework.UI.Ugui.Editor.asmdef) | Editor | `LiteFramework.UI.Ugui`、`LiteFramework.UI.Core`、`UnityEngine.UI`、`Unity.TextMeshPro` | 未设置 |
| [`LiteFramework.Audio.UiBridge`](../../Packages/com.liteframework.audio.unity/Runtime/UiBridge/LiteFramework.Audio.UiBridge.asmdef) | 检测到 `com.liteframework.ui.core` 时定义 `LITEFRAMEWORK_UI_CORE` | `LiteFramework.Core`、`LiteFramework.Audio.Core`、`LiteFramework.UI.Core` | `true` |
| [`LiteFramework.Input.UiBridge`](../../Packages/com.liteframework.input.inputsystem/Runtime/UiBridge/LiteFramework.Input.UiBridge.asmdef) | 检测到 `com.liteframework.ui.core` 时定义 `LITEFRAMEWORK_UI_CORE` | `LiteFramework.Core`、`LiteFramework.Input.Core`、`LiteFramework.UI.Core`、`Unity.InputSystem` | 未设置 |

## 模块索引

| 文档 | 内容 |
| --- | --- |
| [L0 Core 与 Unity](L0_CORE_AND_UNITY.md) | 公开契约、错误码、作用域、启动管线、时钟、事件、命令、状态机、资源、VFS 和 Unity 宿主、适配器及 Editor 校验。 |
| [L1 资源与热更](L1_ASSET_AND_HOTUPDATE.md) | YooAsset 包初始化、清单、补丁、资源与场景，HybridCLR 运行时入口及 Editor 构建导出。 |
| [L1 Audio](L1_AUDIO.md) | Cue、总线、声道调度、Unity 后端、窗口与按钮音效及设置持久化。 |
| [L1 本地化与配置表](L1_LOCALIZATION_AND_CONFIG.md) | 本地化词表、语言切换、格式化、复数、TMP 绑定及 Luban 配置加载、校验和热重载。 |
| [L1 输入系统、对象池与实体表现](L1_INPUT_AND_ENTITY.md) | 输入 Core 与 Input System 的上下文切换、拦截、改键、指针锁定和 UI 桥接，以及实体 Core 与 Unity 的对象池、视图借还和分组回收。 |
| [L1 配置快照、异步、序列化、特效与指针锁定](L1_BATCH3B_UTILITIES.md) | 通用配置快照和 Luban 适配、UniTask 与帧等待、Newtonsoft 和原子存档、Unity VFX 及指针锁定租约。 |
| [L2 UI 与 DOTween](L2_UI_AND_DOTWEEN.md) | 窗口导航、UGUI、安全区、循环列表、Editor 自动绑定与体检、MVP/MVVM、DOTween 默认转场。 |

## 快速装配

将 `FrameworkExampleHost` 放在业务程序集内，并挂到场景对象。若业务使用自己的 asmdef，引用示例中使用的框架运行时程序集（含 Audio UI 桥接）。在 Inspector 指定根 `Canvas` 和热更入口类型名，场景中配置 `EventSystem` 及对应输入模块，并保持根 Canvas 在宿主使用期间有效。YooAsset 包需能解析示例的窗口、音频以及热更资源地址，Panel 的按钮可挂 `UguiClickCue` 并填写 `button.click`。入口类须实现 `IHotUpdateEntry` 并提供公开无参构造函数。Player 需按热更文档导出并收集清单和 DLL，Editor 需能从已编译程序集找到入口。

示例在 Editor 使用 `EditorSimulate`，Player 使用 `Offline`。接 CDN 时选择 `Host` 或 `Web` 并设置对应地址。根作用域依次持有资源包、资源服务、音频后端、音频服务、UGUI 后端和导航服务，关停时逆序释放。

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Asset.YooAsset;
using LiteFramework.Audio.Core;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Audio.UiBridge;
using LiteFramework.Audio.Unity;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Boot;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Scope;
using LiteFramework.HotUpdate.HybridClr;
using LiteFramework.Tween.Dotween;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using LiteFramework.UI.Ugui;
using LiteFramework.Unity.Host;
using UnityEngine;

public sealed class FrameworkExampleHost : AppHostBase
{
    [SerializeField] private Canvas rootCanvas = null;
    [SerializeField] private string entryTypeName = null;

    protected override void ConfigureBoot(AppHostContext context) =>
        context.AddBootStep(new Startup(context.Lifetime, rootCanvas, entryTypeName));

    private sealed class Startup : IBootStep
    {
        private readonly LifetimeScope scope;
        private readonly Canvas canvas;
        private readonly string entryTypeName;

        public Startup(LifetimeScope scope, Canvas canvas, string entryTypeName)
        {
            this.scope = scope;
            this.canvas = canvas;
            this.entryTypeName = entryTypeName;
        }

        public string Name => "装配应用";
        public float Weight => 1f;

        public async Task ExecuteAsync(CancellationToken ct)
        {
            var package = new YooAssetPackageHost();
            scope.OwnAsync(package);
            await package.InitializeAsync(new YooAssetPackageOptions
            {
                PlayMode = Application.isEditor ? YooAssetPlayMode.EditorSimulate : YooAssetPlayMode.Offline
            }, ct);
            await package.UpdateManifestAsync(await package.RequestVersionAsync(ct), ct);
            var patch = package.CreatePatchDownload();
            if (patch.HasDownloads)
                await patch.DownloadAsync(ct: ct);

            IAssetService assets = scope.Register(new YooAssetAssetService(package));
            var hotUpdate = new HybridClrHotUpdateService(assets,
                new HotUpdateOptions { EntryTypeName = entryTypeName });
            await hotUpdate.LoadAsync(ct);

            var cues = new AudioCueRegistry();
            cues.Register(new AudioCueDescriptor("panel.open", "Audio/Open", AudioBus.Ui));
            cues.Register(new AudioCueDescriptor("panel.close", "Audio/Close", AudioBus.Ui));
            cues.Register(new AudioCueDescriptor("button.click", "Audio/Click", AudioBus.Ui));
            var audioBackend = scope.Register(new UnityAudioBackend(assets));
            var audio = scope.Register(new AudioService(cues, audioBackend, new SystemTimeProvider()));

            var windows = new UiWindowRegistry();
            windows.Register(new UiWindowDescriptor("panel", "UI/Panel",
                openCue: "panel.open", closeCue: "panel.close"));
            var backend = scope.Register(new UguiViewBackend(assets, canvas,
                defaultTransitionFactory: DotweenUiTransitionFactory.Create,
                feedbackSink: new UiAudioFeedbackSink(audio)));
            var ui = scope.Register(new UiService(windows, backend,
                lifecycleHooks: new IUiLifecycleHook[] { new UiAudioLifecycleHook(audio) }));

            var entry = hotUpdate.CreateEntry<IHotUpdateEntry>();
            await entry.StartAsync(new AppServices(ui, audio), ct);
            await ui.OpenAsync("panel", ct: ct);
        }
    }

    private sealed class AppServices : IServiceProvider
    {
        private readonly IUiNavigator ui;
        private readonly IAudioService audio;

        public AppServices(IUiNavigator ui, IAudioService audio)
        {
            this.ui = ui;
            this.audio = audio;
        }

        public object GetService(Type serviceType)
        {
            if (serviceType == typeof(IUiNavigator)) return ui;
            if (serviceType == typeof(IAudioService)) return audio;
            return null;
        }
    }
}
```

只接 L0 时，可从 [Core 与 Unity 文档中的最小宿主示例](L0_CORE_AND_UNITY.md#最小宿主示例)开始。
