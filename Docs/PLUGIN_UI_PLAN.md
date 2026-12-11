# LiteFramework UI 插件体系设计方案（`ui.core` + `ui.ugui` + `ui.mvp` + `ui.mvvm`）

## 1. 设计目标与三轴正交架构

UI 插件族遵循 LiteFramework 的 L1/L2 扁平能力包规范，将**运行时调度内核**、**渲染后端**、**表现模式**拆分为三条正交轴，互不硬耦合：

1. **调度内核（必选）**：`com.liteframework.ui.core`（**纯 C#，`noEngineReferences: true`**，仅依赖 `com.liteframework.core`）。负责窗口描述与注册、串行导航门控、分层与全屏遮挡计算、LRU 缓存淘汰、引用计数输入锁、返回键拦截链、生命周期钩子、转场与反馈抽象契约。
2. **渲染后端（可选插槽）**：
   - `com.liteframework.ui.ugui`（本期主落，依赖 `ui.core` + `com.liteframework.unity` + `UnityEngine.UI` + `Unity.TextMeshPro`）：提供 UGUI 视图后端、Canvas/CanvasGroup/GraphicRaycaster 管控、内置零 Rebuild 转场动效、无 Overdraw 点击区、安全区适配、虚拟化循环列表、点击音效 Cue 触发器，以及 Editor 侧自动绑定生成器与 Prefab 静态体检器。
   - `com.liteframework.ui.uitoolkit`（未来按需扩展，依赖 `ui.core` + `com.liteframework.unity`）：实现相同的 `IUiViewBackend` / `IUiViewInstance` 契约，可零改动替换渲染层。
3. **表现模式（互斥二选一）**：
   - `com.liteframework.ui.mvp`（**纯 C#，`noEngineReferences: true`**，仅依赖 `com.liteframework.core` + `com.liteframework.ui.core`）。
   - `com.liteframework.ui.mvvm`（**纯 C#，`noEngineReferences: true`**，仅依赖 `com.liteframework.core` + `com.liteframework.ui.core`）。
   - 两者在 `PackageArchitectureValidator` 中强制禁止互相依赖。

## 2. 旧代码审查与主流对标结论

| 模块 / 能力 | 旧代码现状（`Test` / `MyProject`） | 主流业界标准 | 结论 |
| :--- | :--- | :--- | :--- |
| 导航与并发 | `Test` 使用 `SemaphoreSlim` 串行门控 + `DisplayGeneration` + 每轮 CTS，但绑死 `UniTask` 与 UGUI | Unity Screen Navigator / UFlow 串行队列 + `Task`/`ValueTask` + `CancellationToken` | **留理念，纯 C# 重写** |
| 窗口寻址 | `Test` 使用 `int formId` + `IPageCatalog` 魔法数字 | 字符串 `Key` / 资源地址 + 不可变描述符 `UiWindowDescriptor` | **砍掉旧 ID，改描述符注册表** |
| 层级与遮挡 | `Test` 4 层 + `DepthStride=100` + `Canvas.enabled` 遮挡 | 内核计算可见性与排序值，渲染操作下沉到 `IUiViewInstance` | **抽离到 `IUiViewInstance`** |
| 输入锁与返回键 | `Test` 引用计数 `PauseInput()` + 返回拦截链，但硬绑静态 `UIInput` 与 `EventSystem` | `IDisposable` 令牌锁 + 平台无关 `TryHandleBackAsync()` | **重写为 `AcquireInputLock()` 令牌** |
| 动效与音效 | `Test` 在 `UIService` 内硬耦合 `UIPresentationHost`、`UIAudioPreset`、`ToastHandler`、`ILocalizationService` | 转场接口 `IUiTransition` + 横切生命周期钩子 `IUiLifecycleHook` + 反馈槽 `IUiFeedbackSink` | **彻底解耦，通过扩展点接入** |
| MVP 模式 | `Test` `PageViewBase` 绑死 UGUI/TMP/旧 Dropdown，`PagePresenterBase` 绑死 `UIForm`/`UIService`/Toast | 被动视图接口 `IUiView` + 纯 C# `PresenterBase<TView>` + `ISubPresenter` | **纯 C# 重写** |
| MVVM 模式 | `MyProject` `BindingScope`（零闭包 struct）与 `BindableProperty<T>`（可重入墓碑安全）优秀，缺只读视图/异步命令/列表通知 | CommunityToolkit.Mvvm / R3（`IReadOnlyBindable<T>`、`AsyncRelayCommand`、`ObservableList<T>`） | **保留零闭包核心并补全主流能力** |
| 编辑器工具 | `Test` `UIBindingGenerator` 绑死 `PageViewBase` 与旧 `Dropdown`；`UIPageCheck` 5 项体检很实用 | `[UiBindable]` 通用自动绑定（兼容 MVP/MVVM）+ `TMP_Dropdown` + Prefab 静态体检 | **迁入 `ui.ugui/Editor` 并解耦** |

## 3. UI 动效与音效处理方案

### 3.1 UI 动效（Transitions & Micro-Animations）
- **窗口级进出场转场**：
  - `com.liteframework.ui.core` 定义 `UiTransitionPhase`（`Enter`、`Exit`、`Pause`、`Resume`）与 `IUiTransition`（`ValueTask PlayAsync(UiTransitionPhase phase, CancellationToken ct)`）。
  - `IUiViewInstance` 提供 `PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct)`；`UiService` 在打开/关闭转场期间自动施加窗口级不可交互或全局输入锁，并在 `finally` 中保证释放，防止转场中被连点打断状态。
  - `com.liteframework.ui.ugui` 提供零第三方依赖、零 `Animator` Canvas Rebuild 开销的默认转场组件 **`UguiCanvasTransition`**（基于 `CanvasGroup.alpha` + `RectTransform` 缩放/位移 + `AnimationCurve` + `unscaledDeltaTime`，支持取消后立即复位终态）。
  - **第三方动画库无缝替换**：项目若接入 DOTween / PrimeTween / LitMotion，只需编写实现 `IUiTransition` 的 `MonoBehaviour` 挂在 Prefab 根节点，`UguiViewInstance` 优先取根节点上的 `IUiTransition`，未挂载时退化为瞬间切换。
- **局部微动效**：归属渲染层或业务表现层独立组件，不侵入 `ui.core`；`UguiPrefabValidator` 仍对 `RectTransform` 挂载 `Animator` 发出性能告警。

### 3.2 UI 音效（Window SFX & Control SFX）
- **绝不在 `ui.core` 或 `ui.ugui` 中直接引用 `AudioSource` / FMOD / Wwise**。
- **窗口级音效**：通过 `ui.core` 的 **`IUiLifecycleHook`**（`OnBeforeOpen` / `OnAfterOpen` / `OnBeforeClose` / `OnAfterClose`）横切接入。`UiWindowDescriptor` 携带可选 `OpenCue` / `CloseCue` 字符串键；业务在装配期注册音频钩子桥接具体音频服务，未注册时静默运行。
- **控件级音效**：`ui.core` 定义极简契约 **`IUiFeedbackSink`**（`void PlayCue(string cueId)`，默认 `NullUiFeedbackSink`）；`ui.ugui` 提供轻量组件 **`UguiClickCue`**（Inspector 配置字符串 `cueId`，点击时路由给 `IUiFeedbackSink`），实现 Prefab 配置与音频播放器的完全解耦。

## 4. 四包详细设计

### 4.1 `com.liteframework.ui.core`（UI Batch 1）
- **程序集**：`LiteFramework.UI.Core`（`noEngineReferences: true`，仅引用 `LiteFramework.Core`）
- **命名空间**：`LiteFramework.UI.Core` / `LiteFramework.UI.Core.Contracts`
- **核心契约与类型**：
  - `UiLayer`：`Bottom = 0`、`Window = 1000`、`Popup = 2000`、`Top = 3000`、`System = 4000`（同层步长 `OrderStride = 100`）。
  - `UiWindowMode`：`FullScreen`（遮挡同层及更低层非 System 窗口）、`Overlay`、`Modal`。
  - `UiCachePolicy`：`Destroy`、`Lru`。
  - `UiTransitionPhase`：`Enter`、`Exit`、`Pause`、`Resume`。
  - `UiWindowDescriptor`：`Key`、`AssetAddress`、`Layer`、`Mode`、`CachePolicy`、`AllowMultiple`、`OpenCue`、`CloseCue`。
  - `UiWindowHandle`：不可变句柄（`Id`、`Key`、`Generation`、`IsValid`）。
  - `UiWindowContext`：传递给控制器的上下文（`Handle`、`Descriptor`、`Navigator`、`DisplayToken`）。
  - `IUiWindowRegistry` & `UiWindowRegistry`：按 `Key` 注册与查询 `UiWindowDescriptor`。
  - `IUiViewBackend`：`CreateViewAsync(UiWindowDescriptor, CancellationToken)`、`DestroyView(IUiViewInstance)`、`SetGlobalInputBlocked(bool)`。
  - `IUiViewInstance`：`object ViewRoot`、`SetLayerAndOrder(UiLayer, int)`、`SetVisible(bool visible, bool occluded)`、`SetInteractable(bool)`、`PlayTransitionAsync(UiTransitionPhase, CancellationToken)`。
  - `IUiTransition`：`ValueTask PlayAsync(UiTransitionPhase phase, CancellationToken ct)`。
  - `IUiWindowController` & `IUiWindowControllerFactory`：连接 MVP/MVVM 或自定义控制器。
  - `IUiLifecycleHook`：`OnBeforeOpen`、`OnAfterOpen`、`OnBeforeClose`、`OnAfterClose`（支持多钩子按注册顺序执行）。
  - `IUiFeedbackSink` & `NullUiFeedbackSink`：`PlayCue(string cueId)`。
  - `IBackHandler`：`int Priority`、`ValueTask<bool> OnBackAsync(CancellationToken ct)`。
  - `IUiNavigator` & `UiService`：
    - `OpenAsync(string key, object args = null, CancellationToken ct = default)`
    - `CloseAsync(UiWindowHandle handle, CancellationToken ct = default)` / `CloseByKeyAsync(string key, CancellationToken ct = default)`
    - `CloseTopAsync(CancellationToken ct = default)` / `CloseLayerAsync(UiLayer layer, CancellationToken ct = default)` / `CloseAllAsync(CancellationToken ct = default)`
    - `AcquireInputLock()`（返回 `IDisposable` 令牌，引用计数 > 0 时调用 `backend.SetGlobalInputBlocked(true)`）
    - `RegisterBackHandler(IBackHandler)`（返回 `IDisposable` 注销令牌）与 `TryHandleBackAsync(CancellationToken ct = default)`
    - `ClearCache()`、`Dispose()`
    - 内部模块化拆分：`UiStackTracker`（层级排序与全屏遮挡计算）、`UiLruCache`（可配置容量 `MaxCachedWindows` 的 LRU 淘汰）、`SemaphoreSlim` 串行导航门控。

### 4.2 `com.liteframework.ui.ugui`（UI Batch 1）
- **程序集**：
  - `LiteFramework.UI.Ugui`（引用 `LiteFramework.Core`、`LiteFramework.Unity`、`LiteFramework.UI.Core`、`UnityEngine.UI`、`Unity.TextMeshPro`）
  - `LiteFramework.UI.Ugui.Editor`（`includePlatforms: ["Editor"]`，引用 `LiteFramework.UI.Ugui`、`LiteFramework.UI.Core`、`UnityEngine.UI`、`Unity.TextMeshPro`）
- **Runtime 核心类型**：
  - `UguiViewBackend`：管理 `UIRoot` Canvas 及各 `UiLayer` 子容器；通过 L0 `IAssetService.LoadAsync<GameObject>` 加载 Prefab 并持有 `AssetLease<GameObject>`，销毁实例时归还租约；通过顶层 `NonDrawingGraphic` 遮罩实现全局输入锁（不破坏 `EventSystem` 状态）。
  - `UguiViewInstance`：封装根节点 `Canvas`（`overrideSorting = true`）、`CanvasGroup`、`GraphicRaycaster` 及可选 `IUiTransition`；遮挡或隐藏时关闭 `Canvas.enabled` + `GraphicRaycaster.enabled`，避免 `SetActive(false)` 触发 Mesh 重建。
  - `UguiCanvasTransition`：内置零 Rebuild 进出场转场组件（淡入淡出 + 缩放/位移曲线，支持 `unscaledDeltaTime` 与取消复位）。
  - `NonDrawingGraphic`：继承 `MaskableGraphic`，重写 `OnPopulateMesh` 清空顶点，实现零 Overdraw 透明点击区。
  - `SafeAreaFitter`：根据 `Screen.safeArea` 自动调整锚点，适配刘海屏与底部指示条。
  - `UguiClickCue`：挂载于 `Selectable` / `Button` 节点，点击时通过可注入的 `IUiFeedbackSink` 触发 `cueId` 音效。
  - **循环列表组件**：
    - `RecycledListViewport`（纯 C# 视口窗口与索引计算器，可 EditMode 独立单测）：根据总条目数、滚动偏移、视口尺寸、条目尺寸、间距、列/行数（支持纵向单列、横向单行、网格布局）与预加载缓冲数，精确计算可见区间 `[FirstVisible, LastVisible]` 与各槽位坐标。
    - `UguiRecycledListView`（`MonoBehaviour`，依赖 `ScrollRect`）：基于 `RecycledListViewport` 驱动 `RectTransform` 对象池复用，提供 `SetItemCount(int)`、`RefreshVisible()`、`ScrollToIndex(int)`、以及无闭包/回调绑定接口（`OnBindItem` / `OnRecycleItem`），稳态滚动零 Instantiate/Destroy。
  - `UiBindableAttribute`：标记可被编辑器自动绑定工具扫描的视图脚本（MVP/MVVM/原生 View 通用）。
- **Editor 核心类型**：
  - `UguiBindingGenerator`：菜单 `LiteFramework/UI/生成 UI 绑定`，扫描挂有 `[UiBindable]` 的脚本中未赋值的 `[SerializeField]` 控件引用，按统一前缀规则（`Btn_`、`Txt_`、`Img_`、`Cot_`、`Sld_`、`Tgl_`、`Ddl_`→`TMP_Dropdown`、`Inp_`→`TMP_InputField`、`Lst_`→`UguiRecycledListView`）自动回填并保存 Prefab；自动跳过嵌套 Prefab 与列表模板节点，存在同名歧义时拒绝写入并报错。
  - `UguiPrefabValidator`：菜单 `LiteFramework/UI/检查选中 UI Prefab`，静态检查：根节点缺 `Canvas`/`CanvasGroup`/`GraphicRaycaster`、Missing Script、`RectTransform.anchoredPosition3D.z != 0`、全透明无图 `Image` 勾选 `raycastTarget`（建议换 `NonDrawingGraphic`）、使用 Stencil `Mask`（建议换 `RectMask2D`）、`RectTransform` 挂 `Animator`（建议换 `UguiCanvasTransition` 或 Tween）。

### 4.3 `com.liteframework.ui.mvp`（UI Batch 2）
- **程序集**：`LiteFramework.UI.Mvp`（`noEngineReferences: true`，仅引用 `LiteFramework.Core`、`LiteFramework.UI.Core`）
- **核心类型**：
  - `IUiView`：被动视图标记接口。
  - `IUiPresenter` / `PresenterBase<TView>` / `PresenterBase<TView, TArgs>`：纯 C# Presenter 基类，提供 `View`、`Navigator`、`DisplayToken`、`RegisterSubPresenter(...)` 与对称生命周期 `OnBind / OnShowAsync / OnHideAsync / OnUnbind`。
  - `ISubPresenter` / `SubPresenterBase<TView>`：子模块拆分支持。
  - `MvpWindowController` & `MvpControllerFactory`：实现 `IUiWindowController` / `IUiWindowControllerFactory`，按 `UiKey` 装配 Presenter 并从 `IUiViewInstance.ViewRoot` 绑定 `TView`。

### 4.4 `com.liteframework.ui.mvvm`（UI Batch 2）
- **程序集**：`LiteFramework.UI.Mvvm`（`noEngineReferences: true`，仅引用 `LiteFramework.Core`、`LiteFramework.UI.Core`）
- **核心类型**：
  - `BindingScope`：零闭包 struct-entry 释放域，支持 `Add(Action<object, object>, object, object)` 与 `Add(IDisposable)`，逆序释放。
  - `IReadOnlyBindable<T>` & `BindableProperty<T>`：内置 `EqualityComparer<T>.Default` 脏检查、可重入墓碑安全派发、稳态 0 GC 通知与 `AsReadOnly()` 暴露。
  - `ObservableList<T>` & `ListChangeEvent<T>`：支持 `Add`、`Insert`、`RemoveAt`、`Replace`、`Clear`、`Reset` 的轻量集合通知。
  - `IRelayCommand` / `RelayCommand` / `RelayCommand<T>`：同步命令与 `CanExecute`。
  - `IAsyncRelayCommand` / `AsyncRelayCommand` / `AsyncRelayCommand<T>`：内置 `IsRunning` 状态防重入、`CanExecuteChanged` 通知、以及可选统一异常处理器（默认向上抛出或交由注入的 `Action<Exception>` 路由，不吞异常）。
  - `ViewModelBase` / `ViewModelBase<TArgs>`：内置 `BindingScope`、`Navigator`、`DisplayToken` 与生命周期钩子 `OnShowAsync` / `OnHideAsync` / `OnDispose`。
  - `IMvvmView<TViewModel>` & `MvvmWindowController` & `MvvmControllerFactory`：对接 `ui.core`，在打开/关闭时自动驱动 `View.Bind(vm)` / `View.Unbind()` 与 `vm.Dispose()`。

## 5. `PackageArchitectureValidator` 校验规则更新

在 `com.liteframework.unity/Editor/PackageArchitectureValidator.cs` 中新增 UI 插件族边界检查：
- `com.liteframework.ui.core`：运行时必须 `noEngineReferences: true`，仅允许依赖 `com.liteframework.core`。
- `com.liteframework.ui.ugui`：仅允许依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.liteframework.ui.core` 以及 Unity 官方 UI/TMP 程序集；禁止依赖 `ui.mvp`、`ui.mvvm` 或 L1 资源/热更实现包。
- `com.liteframework.ui.mvp` 与 `com.liteframework.ui.mvvm`：运行时必须 `noEngineReferences: true`，仅允许依赖 `com.liteframework.core`、`com.liteframework.ui.core`，且严格禁止互相依赖。
- L0（`core`、`unity`）禁止反向依赖任何 `com.liteframework.ui.*` 包。

## 6. 分批实施与验收计划

- **UI Batch 1（本批执行）**：
  1. 创建 `Packages/com.liteframework.ui.core/`（含完整纯 C# 内核与 EditMode 单元测试）。
  2. 创建 `Packages/com.liteframework.ui.ugui/`（含 UGUI 后端、内置转场、`NonDrawingGraphic`、`SafeAreaFitter`、`UguiClickCue`、`RecycledListViewport` + `UguiRecycledListView`、Editor 绑定生成器与静态体检器、EditMode + PlayMode 测试）。
  3. 更新 `PackageArchitectureValidator.cs` 的 UI 插件族规则。
  4. 验收标准：Unity 零编译错误、全部 EditMode/PlayMode 测试通过、`Validate Packages` 0 错误 0 警告、所有框架 `.cs` 文件遵守中文 XML 文档注释规范（无英文头注、无占位符注释）。
- **UI Batch 2（下批执行）**：
  1. 创建 `Packages/com.liteframework.ui.mvp/` 与 `Packages/com.liteframework.ui.mvvm/` 及其完整纯 C# EditMode 单元测试。
  2. 验证 MVP / MVVM 互斥边界、零引擎依赖与完整生命周期集成测试。

## 7. DOTween 动效插件扩展（`com.demigiant.dotween` + `com.liteframework.tween.dotween`）

为保持 `com.liteframework.ui.ugui` 对第三方动效库零硬依赖，同时将框架默认 UI 转场升级为 DOTween：

1. **Vendor 嵌入包 `Packages/com.demigiant.dotween/`**：
   - 从 `E:\unityProject\Test\Assets\ThirdParty\Plugins\Demigiant\DOTween` 迁移 `DOTween.dll`、`DOTween.XML`、`Editor/`、`Modules/`（含 `DOTween.Modules.asmdef`）及对应 `.meta`，补齐 `package.json`（不迁入 `UniTask.DOTween`）。
2. **插件包 `Packages/com.liteframework.tween.dotween/`**：
   - 依赖：`com.liteframework.core`、`com.liteframework.unity`、`com.liteframework.ui.core`、`com.demigiant.dotween`（以及 `UnityEngine.UI`）。
   - `DotweenAwaitExtensions`：纯 C# `Task`/`ValueTask` 的 DOTween 异步等待扩展（`AwaitAsync(this Tween, CancellationToken, bool completeOnCancel = false)`）。
   - `DotweenUiTransition`（`MonoBehaviour, IUiTransition`）：基于 DOTween `Sequence` 驱动 `CanvasGroup.DOFade` + `RectTransform.DOScale` + `RectTransform.DOAnchorPos`（`SetUpdate(true)` 非缩放时间），支持取消/销毁自动 `Kill` 并复位终态。
   - `DotweenUiTransitionFactory`：提供默认转场工厂 `Create(GameObject root)`，通过 `UguiViewBackend` 的可选参数 `defaultTransitionFactory` 注入，成为默认 UI 转场实现；未安装 `tween.dotween` 时 `ui.ugui` 仍可独立编译并回退到 `UguiCanvasTransition` 或无转场。
3. **Validator 规则**：
   - `PackageArchitectureValidator` 校验 `com.liteframework.tween.dotween` 的依赖边界（仅允许依赖 `core`、`unity`、`ui.core`、`com.demigiant.dotween`、`DOTween.Modules`、`DOTween.dll`、`UnityEngine.UI`），且禁止 `L0`、`ui.core`、`ui.ugui`、`ui.mvp`、`ui.mvvm` 反向依赖 `tween.dotween`。
