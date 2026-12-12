# L2 UI 与 DOTween API

[返回 API 总览](README.md) · [UI Core](#ui-core) · [UGUI](#ugui) · [MVP](#mvp) · [MVVM](#mvvm) · [DOTween](#dotween)

`com.liteframework.ui` 在 `Runtime/Core/`、`Runtime/UGUI/` 和 `Editor/` 分别提供 `LiteFramework.UI.Core`、`LiteFramework.UI.Ugui` 和 `LiteFramework.UI.Ugui.Editor`。MVP 和 MVVM 各自作为独立 UPM 包依赖 `com.liteframework.ui`，运行时程序集只引用 Core 和 UI Core。

## UI Core

`LiteFramework.UI.Core` 提供纯 C# 窗口注册、导航、缓存和生命周期。实现位于 `LiteFramework.UI.Core`，契约与窗口数据位于 `LiteFramework.UI.Core.Contracts`。

| 导航参数或结果 | 行为 |
| --- | --- |
| `key`、`assetAddress` | 窗口标识与后端加载地址。注册键须唯一。 |
| `layer`、`mode` | 默认 `Window` 与 `Overlay`。`FullScreen` 遮挡较低窗口（`System` 层除外），`Modal` 阻止下层交互，`Overlay` 用于叠加。 |
| `cachePolicy`、`maxCachedWindows` | 默认 `Destroy` 与全局缓存容量 `8`。`Lru` 缓存关闭后的视图实例，淘汰时释放视图。缓存复用时会创建新的控制器及显示生命周期。 |
| `allowMultiple` | 默认 `false`。重复打开已显示的同键窗口时返回现有句柄。 |
| `openCue`、`closeCue` | 可选提示音键，由生命周期钩子读取。 |
| `UiWindowHandle` | 用 `IsValid` 检查打开结果，`Generation` 区分重复使用的视图的不同显示周期。 |
| `UiWindowContext.DisplayToken` | 关闭或回收窗口时取消，可用于生命周期内的业务任务。 |
| 关闭方法 | 单窗口关闭返回是否找到并关闭，按层或全部关闭返回数量。 |
| 返回键与输入锁 | 返回处理器按 `Priority` 从高到低尝试，未消费时关闭栈顶。输入锁由可释放令牌计数，锁定时返回操作会被消费。 |

打开顺序为创建或取缓存视图、执行 `OnBeforeOpen`、创建和打开控制器、入栈并播放转场、执行 `OnAfterOpen`。关闭时先调用 `OnBeforeClose`，随后退出转场、取消显示令牌、关闭和释放控制器、回收视图，再调用 `OnAfterClose`。导航操作串行执行，生命周期回调中等待同一服务的嵌套导航会抛出 `InvalidOperationException`。

未注册的键记录 `UiErrorCodes.WindowNotRegistered`（`ui.window-not-registered`），后端返回空视图记录 `UiErrorCodes.InvalidView`（`ui.invalid-view`），两者均返回无效句柄。后端抛出的加载失败等异常由调用方处理。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`UiService`](../../Packages/com.liteframework.ui/Runtime/Core/UiService.cs) | 默认导航实现，管理窗口栈、缓存、输入锁和生命周期。 |
| [`UiWindowRegistry`](../../Packages/com.liteframework.ui/Runtime/Core/UiWindowRegistry.cs) | 内存窗口注册表。 |
| [`NullUiFeedbackSink`](../../Packages/com.liteframework.ui/Runtime/Core/UiWindowRegistry.cs) | 无操作反馈输出。 |
| [`IUiNavigator`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiNavigator.cs) | 开关、返回、缓存和输入锁的导航契约。 |
| [`IBackHandler`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiNavigator.cs) | 按优先级处理返回操作。 |
| [`IUiFeedbackSink`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiNavigator.cs) | 按 Cue ID 触发控件反馈。 |
| [`IUiViewBackend`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiViewBackend.cs) | 创建、销毁视图与切换全局输入遮挡。 |
| [`IUiViewInstance`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiViewBackend.cs) | 视图根及层级、可见性、交互和转场操作。 |
| [`IUiTransition`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiViewBackend.cs) | 四种窗口转场阶段的播放入口。 |
| [`IUiWindowController`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiWindowController.cs) | 窗口业务控制器的打开、关闭和释放。 |
| [`IUiWindowControllerFactory`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiWindowController.cs) | 从窗口上下文和视图实例创建控制器。 |
| [`IUiLifecycleHook`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiWindowController.cs) | 窗口开关前后的扩展回调。 |
| [`IUiWindowRegistry`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/IUiWindowRegistry.cs) | 注册及查询描述符。 |
| [`UiErrorCodes`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/UiErrorCodes.cs) | 窗口缺失或视图无效时的警告标识。 |
| [`UiWindowContext`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/UiWindowContext.cs) | 窗口句柄、描述符、导航器及显示令牌。 |
| [`UiLayer`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/UiWindowDescriptor.cs) | 渲染层及排序基值。 |
| [`UiWindowMode`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/UiWindowDescriptor.cs) | 窗口叠放和交互策略。 |
| [`UiCachePolicy`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/UiWindowDescriptor.cs) | 关闭后的视图保留策略。 |
| [`UiTransitionPhase`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/UiWindowDescriptor.cs) | 进入、退出、暂停和恢复阶段。 |
| [`UiWindowDescriptor`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/UiWindowDescriptor.cs) | 窗口配置。 |
| [`UiWindowHandle`](../../Packages/com.liteframework.ui/Runtime/Core/Contracts/UiWindowHandle.cs) | 一轮窗口显示的标识。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class UiService : IUiNavigator
    public UiService(IUiWindowRegistry registry, IUiViewBackend backend, int maxCachedWindows = 8, IUiWindowControllerFactory controllerFactory = null, IEnumerable<IUiLifecycleHook> lifecycleHooks = null, ILogger logger = null)
    public int MaxCachedWindows { get; }
    public ValueTask<UiWindowHandle> OpenAsync(string key, object args = null, CancellationToken ct = default)
    public ValueTask<bool> CloseAsync(UiWindowHandle handle, CancellationToken ct = default)
    public ValueTask<bool> CloseByKeyAsync(string key, CancellationToken ct = default)
    public ValueTask<bool> CloseTopAsync(CancellationToken ct = default)
    public ValueTask<int> CloseLayerAsync(UiLayer layer, CancellationToken ct = default)
    public ValueTask<int> CloseAllAsync(CancellationToken ct = default)
    public IDisposable AcquireInputLock()
    public IDisposable RegisterBackHandler(IBackHandler handler)
    public async ValueTask<bool> TryHandleBackAsync(CancellationToken ct = default)
    public void ClearCache()
    public void Dispose()

public sealed class UiWindowRegistry : IUiWindowRegistry
    public void Register(UiWindowDescriptor descriptor)
    public bool TryGet(string key, out UiWindowDescriptor descriptor)

public sealed class NullUiFeedbackSink : IUiFeedbackSink
    public void PlayCue(string cueId)

public interface IUiNavigator : IDisposable
    ValueTask<UiWindowHandle> OpenAsync(string key, object args = null, CancellationToken ct = default)
    ValueTask<bool> CloseAsync(UiWindowHandle handle, CancellationToken ct = default)
    ValueTask<bool> CloseByKeyAsync(string key, CancellationToken ct = default)
    ValueTask<bool> CloseTopAsync(CancellationToken ct = default)
    ValueTask<int> CloseLayerAsync(UiLayer layer, CancellationToken ct = default)
    ValueTask<int> CloseAllAsync(CancellationToken ct = default)
    IDisposable AcquireInputLock()
    IDisposable RegisterBackHandler(IBackHandler handler)
    ValueTask<bool> TryHandleBackAsync(CancellationToken ct = default)
    void ClearCache()

public interface IBackHandler
    int Priority { get; }
    ValueTask<bool> OnBackAsync(CancellationToken ct)

public interface IUiFeedbackSink
    void PlayCue(string cueId)

public interface IUiViewBackend
    ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct)
    void DestroyView(IUiViewInstance view)
    void SetGlobalInputBlocked(bool blocked)

public interface IUiViewInstance
    object ViewRoot { get; }
    void SetLayerAndOrder(UiLayer layer, int order)
    void SetVisible(bool visible, bool occluded)
    void SetInteractable(bool interactable)
    ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct)

public interface IUiTransition
    ValueTask PlayAsync(UiTransitionPhase phase, CancellationToken ct)

public interface IUiWindowController : IDisposable
    ValueTask OnOpenAsync(UiWindowContext context, object args, CancellationToken ct)
    ValueTask OnCloseAsync(UiWindowContext context, CancellationToken ct)

public interface IUiWindowControllerFactory
    IUiWindowController Create(UiWindowContext context, IUiViewInstance view)

public interface IUiLifecycleHook
    ValueTask OnBeforeOpen(UiWindowContext context, CancellationToken ct)
    ValueTask OnAfterOpen(UiWindowContext context, CancellationToken ct)
    ValueTask OnBeforeClose(UiWindowContext context, CancellationToken ct)
    ValueTask OnAfterClose(UiWindowContext context, CancellationToken ct)

public interface IUiWindowRegistry
    void Register(UiWindowDescriptor descriptor)
    bool TryGet(string key, out UiWindowDescriptor descriptor)

public static class UiErrorCodes
    public static readonly ErrorCode WindowNotRegistered = new ErrorCode("ui.window-not-registered")
    public static readonly ErrorCode InvalidView = new ErrorCode("ui.invalid-view")

public sealed class UiWindowContext
    public UiWindowHandle Handle { get; }
    public UiWindowDescriptor Descriptor { get; }
    public IUiNavigator Navigator { get; }
    public CancellationToken DisplayToken { get; }

public enum UiLayer
    Bottom = 0, Window = 1000, Popup = 2000, Top = 3000, System = 4000

public enum UiWindowMode
    FullScreen, Overlay, Modal

public enum UiCachePolicy
    Destroy, Lru

public enum UiTransitionPhase
    Enter, Exit, Pause, Resume

public sealed class UiWindowDescriptor
    public UiWindowDescriptor(string key, string assetAddress, UiLayer layer = UiLayer.Window, UiWindowMode mode = UiWindowMode.Overlay, UiCachePolicy cachePolicy = UiCachePolicy.Destroy, bool allowMultiple = false, string openCue = null, string closeCue = null)
    public string Key { get; }
    public string AssetAddress { get; }
    public UiLayer Layer { get; }
    public UiWindowMode Mode { get; }
    public UiCachePolicy CachePolicy { get; }
    public bool AllowMultiple { get; }
    public string OpenCue { get; }
    public string CloseCue { get; }

public readonly struct UiWindowHandle : IEquatable<UiWindowHandle>
    public Guid Id { get; }
    public string Key { get; }
    public long Generation { get; }
    public bool IsValid { get; }
    public bool Equals(UiWindowHandle other)
    public override bool Equals(object obj)
    public override int GetHashCode()
    public static bool operator ==(UiWindowHandle left, UiWindowHandle right)
    public static bool operator !=(UiWindowHandle left, UiWindowHandle right)
```

</details>

## UGUI

UGUI 后端的运行时程序集和命名空间均为 `LiteFramework.UI.Ugui`。应用提供根 `Canvas` 和 `IAssetService`，后端创建分层容器及全局射线遮罩。窗口 Prefab 从 `AssetAddress` 加载，视图存活期间持有资源租约。场景使用匹配 UI 输入方式的 `EventSystem`。

| 组件或参数 | 接入 |
| --- | --- |
| `UguiViewBackend.defaultTransitionFactory` | 默认 `null`。实例先读取 Prefab 根的 `IUiTransition`，缺少时才调用工厂。 |
| `UguiViewBackend.feedbackSink` | 默认 `null`。实例化时注入 Prefab 下的 `UguiClickCue`，包含未激活子节点。 |
| `UguiCanvasTransition` | 挂在窗口根节点。默认时长 `0.2f`，进入缩放 `(0.96, 0.96, 1)`，位移 `(0, -12)`，使用非缩放时间。 |
| `SafeAreaFitter` | 挂在安全区内容容器的 `RectTransform`，按 `Screen.safeArea` 更新归一化锚点。 |
| `UguiRecycledListView` | 与 `ScrollRect` 同挂。指定内容根和固定尺寸条目模板，`_columns = 1`、`_rows = 1`、`_buffer = 1`，两轴间距默认 `0`。按主滚动轴和可见区复用实例。 |
| `OnBindItem`、`OnRecycleItem` | 参数为条目 `RectTransform` 及索引。每次收到绑定回调都要刷新条目并替换旧监听。槽位停用或移出池时通知回收。回收回调可按条目对象清理旧状态。 |

应用先设定条目回调，再调用 `SetItemCount`。同一批数据内容更新后可调用 `RefreshVisible`，用 `ScrollToIndex` 跳转到合法索引。后端与导航器由应用持有，关闭时先释放导航器，再释放后端。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`NonDrawingGraphic`](../../Packages/com.liteframework.ui/Runtime/UGUI/NonDrawingGraphic.cs) | 参与射线命中但不生成绘制网格的 Graphic。 |
| [`RecycledListSlot`](../../Packages/com.liteframework.ui/Runtime/UGUI/RecycledListViewport.cs) | 记录池槽号、数据索引和位置。 |
| [`RecycledListViewport`](../../Packages/com.liteframework.ui/Runtime/UGUI/RecycledListViewport.cs) | 计算池大小、内容长度、可见区间与槽位坐标。 |
| [`UguiCanvasTransition`](../../Packages/com.liteframework.ui/Runtime/UGUI/UguiCanvasTransition.cs) | 基于 CanvasGroup 和 RectTransform 的窗口转场。 |
| [`SafeAreaFitter`](../../Packages/com.liteframework.ui/Runtime/UGUI/UguiCanvasTransition.cs) | 跟踪屏幕安全区并调整锚点。 |
| [`UguiClickCue`](../../Packages/com.liteframework.ui/Runtime/UGUI/UguiCanvasTransition.cs) | 将指针点击转发为配置的反馈键。 |
| [`UguiRecycledListView`](../../Packages/com.liteframework.ui/Runtime/UGUI/UguiRecycledListView.cs) | 固定项尺寸的循环列表组件。 |
| [`UguiViewBackend`](../../Packages/com.liteframework.ui/Runtime/UGUI/UguiViewBackend.cs) | UGUI 分层、实例及全局输入遮罩。 |
| [`UguiViewInstance`](../../Packages/com.liteframework.ui/Runtime/UGUI/UguiViewBackend.cs) | 视图显示、交互、转场和资源租约持有者。 |
| [`UiBindableAttribute`](../../Packages/com.liteframework.ui/Runtime/UGUI/UiBindableAttribute.cs) | 标记可自动填充引用的视图脚本。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class NonDrawingGraphic : MaskableGraphic
    protected override void OnPopulateMesh(VertexHelper vertexHelper)
    protected override void UpdateMaterial()

public readonly struct RecycledListSlot
    public RecycledListSlot(int poolIndex, int itemIndex, float x, float y)
    public int PoolIndex { get; }
    public int ItemIndex { get; }
    public float X { get; }
    public float Y { get; }

public sealed class RecycledListViewport
    public RecycledListViewport(bool vertical, int columns, int rows, float itemWidth, float itemHeight, float spacingX, float spacingY, int buffer)
    public bool Vertical { get; }
    public int Columns { get; }
    public int Rows { get; }
    public float ItemWidth { get; }
    public float ItemHeight { get; }
    public float SpacingX { get; }
    public float SpacingY { get; }
    public int Buffer { get; }
    public int GetPoolSize(float viewportWidth, float viewportHeight)
    public int GetFirstVisible(int itemCount, float offset)
    public int GetLastVisible(int itemCount, float viewportWidth, float viewportHeight, float offset)
    public RecycledListSlot GetSlot(int poolIndex, int itemIndex)
    public float GetContentLength(int itemCount)

public sealed class UguiCanvasTransition : MonoBehaviour, IUiTransition
    public async ValueTask PlayAsync(UiTransitionPhase phase, CancellationToken ct)

public sealed class SafeAreaFitter : MonoBehaviour

public sealed class UguiClickCue : MonoBehaviour, IPointerClickHandler
    public void Initialize(IUiFeedbackSink sink)
    public void OnPointerClick(PointerEventData eventData)

public sealed class UguiRecycledListView : MonoBehaviour
    public Action<RectTransform, int> OnBindItem { get; set; }
    public Action<RectTransform, int> OnRecycleItem { get; set; }
    public void SetItemCount(int count)
    public void RefreshVisible()
    public void ScrollToIndex(int index)

public sealed class UguiViewBackend : IUiViewBackend, IDisposable
    public UguiViewBackend(IAssetService assets, Canvas rootCanvas, Func<GameObject, IUiTransition> defaultTransitionFactory = null, IUiFeedbackSink feedbackSink = null)
    public async ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct)
    public void DestroyView(IUiViewInstance view)
    public void SetGlobalInputBlocked(bool blocked)
    public void Dispose()

public sealed class UguiViewInstance : IUiViewInstance, IDisposable
    public UguiViewInstance(GameObject root, IDisposable lease, Func<GameObject, IUiTransition> defaultTransitionFactory = null)
    public object ViewRoot { get; }
    public void SetLayerAndOrder(UiLayer layer, int order)
    public void SetVisible(bool visible, bool occluded)
    public void SetInteractable(bool interactable)
    public ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct)
    public void Dispose()

public sealed class UiBindableAttribute : Attribute
```

</details>

```csharp
using LiteFramework.UI.Ugui;

public static class RecycledListExample
{
    public static void Show(UguiRecycledListView list, string[] labels)
    {
        list.OnBindItem = (item, index) => item.gameObject.name = labels[index];
        list.OnRecycleItem = (item, _) => item.gameObject.name = "待复用";
        list.SetItemCount(labels.Length);
        if (labels.Length > 0)
            list.ScrollToIndex(0);
    }
}
```

### Editor 自动绑定与 Prefab 体检

程序集和命名空间均为 `LiteFramework.UI.Ugui.Editor`。

| 菜单 | 行为 |
| --- | --- |
| `LiteFramework/UI/生成 UI 绑定` | 选中 Prefab 根。根上的视图脚本标注 `[UiBindable]`，字段标注 `[SerializeField]` 且类型派生自 `Component`。例如 `_Btn_Close` 匹配名为 `Btn_Close` 的子对象。名称按大小写完整匹配，范围包含未激活子节点。`Ddl_`、`Inp_`、`Lst_` 分别固定读取 `TMP_Dropdown`、`TMP_InputField`、`UguiRecycledListView`，其余按字段类型读取。找到引用时赋值并保存 Prefab。 |
| `LiteFramework/UI/检查选中 UI Prefab` | 根缺少 `Canvas`、`CanvasGroup` 或 `GraphicRaycaster`，以及层级中存在 Missing Script 时记录错误。RectTransform Z 非零、全透明且接收射线的 `Image`、`Mask`、RectTransform 上的 `Animator` 会有警告。 |
| `UguiPrefabValidator.CollectErrors` | 返回根节点缺少的三个必要组件名称，可用于 Editor 脚本检查。 |

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`UguiBindingGenerator`](../../Packages/com.liteframework.ui/Editor/UguiBindingGenerator.cs) | 将子控件引用赋给选中 Prefab 根上的可绑定脚本。 |
| [`UguiPrefabValidator`](../../Packages/com.liteframework.ui/Editor/UguiPrefabValidator.cs) | 静态检查组件及层级。 |

<details>
<summary>查看声明和签名</summary>

```text
public static class UguiBindingGenerator
    public static void GenerateSelected()

public static class UguiPrefabValidator
    public static void ValidateSelected()
    public static string[] CollectErrors(GameObject root)
```

</details>

## MVP

`com.liteframework.ui.mvp` 的程序集和命名空间为 `LiteFramework.UI.Mvp`。以窗口键注册 Presenter 创建委托，并在 UGUI 应用中从视图根 `GameObject` 显式选取实现了 `IUiView` 的组件，将工厂传给 `UiService.controllerFactory`。

`PresenterBase<TView>` 提供 `OnBind`、`OnShowAsync`、`OnHideAsync`、`OnUnbind` 和子 Presenter 注册。`PresenterBase<TView, TArgs>` 将打开参数转成 `TArgs` 交给强类型 `OnShowAsync`。公开的绑定和显示入口也可以通过 `IUiPresenter` 调用。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`IUiView`](../../Packages/com.liteframework.ui.mvp/Runtime/IUiPresenter.cs) | 视图标记接口。 |
| [`IUiPresenter`](../../Packages/com.liteframework.ui.mvp/Runtime/IUiPresenter.cs) | 绑定视图、显示、隐藏和释放的契约。 |
| [`ISubPresenter`](../../Packages/com.liteframework.ui.mvp/Runtime/IUiPresenter.cs) | 可由父 Presenter 管理的子 Presenter。 |
| [`MvpControllerFactory`](../../Packages/com.liteframework.ui.mvp/Runtime/MvpControllerFactory.cs) | 按窗口键创建 Presenter 并选择视图。 |
| [`MvpWindowController`](../../Packages/com.liteframework.ui.mvp/Runtime/MvpWindowController.cs) | 把窗口回调转发给 Presenter。 |
| [`PresenterBase<TView>`](../../Packages/com.liteframework.ui.mvp/Runtime/PresenterBase.cs) | 提供视图、导航、显示令牌及可覆写生命周期。 |
| [`PresenterBase<TView, TArgs>`](../../Packages/com.liteframework.ui.mvp/Runtime/PresenterBase.cs) | 提供视图、导航、显示令牌及可覆写生命周期。 |
| [`SubPresenterBase<TView>`](../../Packages/com.liteframework.ui.mvp/Runtime/PresenterBase.cs) | 可注册到父 Presenter 的基类。 |

<details>
<summary>查看声明和签名</summary>

```text
public interface IUiView

public interface IUiPresenter : IDisposable
    void Bind(object view, UiWindowContext context)
    ValueTask ShowAsync(object args, CancellationToken ct)
    ValueTask HideAsync(CancellationToken ct)

public interface ISubPresenter : IUiPresenter

public sealed class MvpControllerFactory : IUiWindowControllerFactory
    public void Register(string key, Func<IUiPresenter> createPresenter, Func<object, IUiView> selectView = null)
    public IUiWindowController Create(UiWindowContext context, IUiViewInstance view)

public sealed class MvpWindowController : IUiWindowController
    public MvpWindowController(IUiPresenter presenter, object view)
    public ValueTask OnOpenAsync(UiWindowContext context, object args, CancellationToken ct)
    public ValueTask OnCloseAsync(UiWindowContext context, CancellationToken ct)
    public void Dispose()

public abstract class PresenterBase<TView> : IUiPresenter where TView : class, IUiView
    protected TView View { get; private set; }
    protected IUiNavigator Navigator { get; }
    protected CancellationToken DisplayToken { get; }
    protected void RegisterSubPresenter(ISubPresenter presenter, IUiView view)
    protected void RegisterSubPresenter(ISubPresenter presenter)
    public void Dispose()
    protected virtual void OnBind()
    protected virtual ValueTask OnShowAsync(CancellationToken ct)
    protected virtual ValueTask OnHideAsync(CancellationToken ct)
    protected virtual void OnUnbind()

public abstract class PresenterBase<TView, TArgs> : PresenterBase<TView> where TView : class, IUiView
    protected abstract ValueTask OnShowAsync(TArgs args, CancellationToken ct)

public abstract class SubPresenterBase<TView> : PresenterBase<TView>, ISubPresenter where TView : class, IUiView
```

</details>

```csharp
using LiteFramework.UI.Mvp;
using UnityEngine;

public sealed class MvpPanelView : MonoBehaviour, IUiView { }
public sealed class MvpPanelPresenter : PresenterBase<MvpPanelView> { }

public static class MvpExample
{
    public static MvpControllerFactory Create()
    {
        var factory = new MvpControllerFactory();
        factory.Register("panel", () => new MvpPanelPresenter(),
            root => ((GameObject)root).GetComponent<MvpPanelView>());
        return factory;
    }
}
```

## MVVM

`com.liteframework.ui.mvvm` 的程序集和命名空间为 `LiteFramework.UI.Mvvm`。将 `MvvmControllerFactory` 传给 `UiService.controllerFactory`，按窗口键注册 ViewModel 与视图选择器。视图实现 `IMvvmView<TViewModel>`，用 `BindableProperty<T>.Bind` 绑定值，传入 ViewModel 的 `Scope` 可在释放时退订。`ViewModelBase<TArgs>` 通过受保护的 `Args` 提供打开参数。

同步和异步命令通过 `CanExecute` 暴露可用性，状态变化可调用 `NotifyCanExecuteChanged`。异步命令通过 `IsRunning` 表示执行中。`ObservableList<T>` 报告集合变更，可用来更新循环列表的数据与项数。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`IAsyncRelayCommand`](../../Packages/com.liteframework.ui.mvvm/Runtime/AsyncRelayCommand.cs) | 对象参数异步命令契约。 |
| [`AsyncRelayCommand`](../../Packages/com.liteframework.ui.mvvm/Runtime/AsyncRelayCommand.cs) | 无参或强类型参数的异步命令。 |
| [`AsyncRelayCommand<T>`](../../Packages/com.liteframework.ui.mvvm/Runtime/AsyncRelayCommand.cs) | 无参或强类型参数的异步命令。 |
| [`IReadOnlyBindable<T>`](../../Packages/com.liteframework.ui.mvvm/Runtime/BindableProperty.cs) | 暴露值和订阅，不开放赋值。 |
| [`BindableProperty<T>`](../../Packages/com.liteframework.ui.mvvm/Runtime/BindableProperty.cs) | 按值变化通知监听者，默认绑定时推送当前值。 |
| [`BindingScope`](../../Packages/com.liteframework.ui.mvvm/Runtime/BindingScope.cs) | 集中登记并释放绑定。 |
| [`MvvmControllerFactory`](../../Packages/com.liteframework.ui.mvvm/Runtime/MvvmControllerFactory.cs) | 按窗口键创建 ViewModel 并选择视图。 |
| [`IMvvmView<in TViewModel>`](../../Packages/com.liteframework.ui.mvvm/Runtime/MvvmWindowController.cs) | 视图绑定及解绑契约。 |
| [`MvvmWindowController`](../../Packages/com.liteframework.ui.mvvm/Runtime/MvvmWindowController.cs) | 协调视图绑定和 ViewModel 生命周期。 |
| [`ListChangeKind`](../../Packages/com.liteframework.ui.mvvm/Runtime/ObservableList.cs) | 集合变化类型。 |
| [`ListChangeEvent<T>`](../../Packages/com.liteframework.ui.mvvm/Runtime/ObservableList.cs) | 变化类型、索引及新旧值。 |
| [`ObservableList<T>`](../../Packages/com.liteframework.ui.mvvm/Runtime/ObservableList.cs) | 具有变更事件的只读列表接口实现，提供显式修改方法。 |
| [`IRelayCommand`](../../Packages/com.liteframework.ui.mvvm/Runtime/RelayCommand.cs) | 对象参数同步命令契约。 |
| [`RelayCommand`](../../Packages/com.liteframework.ui.mvvm/Runtime/RelayCommand.cs) | 无参或强类型参数的同步命令。 |
| [`RelayCommand<T>`](../../Packages/com.liteframework.ui.mvvm/Runtime/RelayCommand.cs) | 无参或强类型参数的同步命令。 |
| [`ViewModelBase`](../../Packages/com.liteframework.ui.mvvm/Runtime/ViewModelBase.cs) | 管理绑定域及显示、隐藏、释放钩子。 |
| [`ViewModelBase<TArgs>`](../../Packages/com.liteframework.ui.mvvm/Runtime/ViewModelBase.cs) | 管理绑定域及显示、隐藏、释放钩子。 |

<details>
<summary>查看声明和签名</summary>

```text
public interface IAsyncRelayCommand
    event Action CanExecuteChanged
    bool IsRunning { get; }
    bool CanExecute(object parameter = null)
    Task ExecuteAsync(object parameter = null, CancellationToken ct = default)
    void NotifyCanExecuteChanged()

public sealed class AsyncRelayCommand : IAsyncRelayCommand
    public AsyncRelayCommand(Func<CancellationToken, Task> execute, Func<bool> canExecute = null, Action<Exception> onException = null)
    public event Action CanExecuteChanged { add; remove; }
    public bool IsRunning { get; }
    public bool CanExecute()
    public Task ExecuteAsync(CancellationToken ct = default)
    public void NotifyCanExecuteChanged()

public sealed class AsyncRelayCommand<T> : IAsyncRelayCommand
    public AsyncRelayCommand(Func<T, CancellationToken, Task> execute, Func<T, bool> canExecute = null, Action<Exception> onException = null)
    public event Action CanExecuteChanged
    public bool IsRunning { get; }
    public bool CanExecute(T parameter)
    public async Task ExecuteAsync(T parameter, CancellationToken ct = default)
    public void NotifyCanExecuteChanged()

public interface IReadOnlyBindable<T>
    T Value { get; }
    void Bind(Action<T> listener, BindingScope scope = null, bool invokeImmediately = true)
    void Unbind(Action<T> listener)

public sealed class BindableProperty<T> : IReadOnlyBindable<T>
    public BindableProperty(T initialValue = default)
    public T Value { get; set; }
    public IReadOnlyBindable<T> AsReadOnly()
    public void Bind(Action<T> listener, BindingScope scope = null, bool invokeImmediately = true)
    public void Unbind(Action<T> listener)

public sealed class BindingScope : IDisposable
    public BindingScope(int capacity = 16)
    public int Count { get; }
    public void Add(Action<object, object> release, object target, object argument = null)
    public void Add(IDisposable resource)
    public void Dispose()

public sealed class MvvmControllerFactory : IUiWindowControllerFactory
    public void Register<TViewModel>(string key, Func<TViewModel> createViewModel, Func<object, IMvvmView<TViewModel>> selectView = null) where TViewModel : ViewModelBase
    public IUiWindowController Create(UiWindowContext context, IUiViewInstance view)

public interface IMvvmView<in TViewModel> where TViewModel : ViewModelBase
    void Bind(TViewModel viewModel)
    void Unbind()

public sealed class MvvmWindowController : IUiWindowController
    public static MvvmWindowController Create<TViewModel>(TViewModel viewModel, IMvvmView<TViewModel> view) where TViewModel : ViewModelBase
    public ValueTask OnOpenAsync(UiWindowContext context, object args, CancellationToken ct)
    public ValueTask OnCloseAsync(UiWindowContext context, CancellationToken ct)
    public void Dispose()

public enum ListChangeKind
    Add, Insert, RemoveAt, Replace, Clear, Reset

public readonly struct ListChangeEvent<T>
    public ListChangeKind Kind { get; }
    public int Index { get; }
    public T OldValue { get; }
    public T NewValue { get; }

public sealed class ObservableList<T> : IReadOnlyList<T>
    public event Action<ListChangeEvent<T>> Changed
    public int Count { get; }
    public T this[int index] { get; }
    public void Add(T item)
    public void Insert(int index, T item)
    public void RemoveAt(int index)
    public void Replace(int index, T item)
    public void Clear()
    public void Reset(IEnumerable<T> items)
    public List<T>.Enumerator GetEnumerator()

public interface IRelayCommand
    event Action CanExecuteChanged
    bool CanExecute(object parameter = null)
    void Execute(object parameter = null)
    void NotifyCanExecuteChanged()

public sealed class RelayCommand : IRelayCommand
    public RelayCommand(Action execute, Func<bool> canExecute = null)
    public event Action CanExecuteChanged
    public bool CanExecute()
    public void Execute()
    public void NotifyCanExecuteChanged()

public sealed class RelayCommand<T> : IRelayCommand
    public RelayCommand(Action<T> execute, Func<T, bool> canExecute = null)
    public event Action CanExecuteChanged
    public bool CanExecute(T parameter)
    public void Execute(T parameter)
    public void NotifyCanExecuteChanged()

public abstract class ViewModelBase : IDisposable
    public BindingScope Scope { get; } = new BindingScope()
    public bool IsDisposed { get; private set; }
    protected IUiNavigator Navigator { get; }
    protected CancellationToken DisplayToken { get; }
    public void Dispose()
    protected virtual ValueTask OnShowAsync(CancellationToken ct)
    protected virtual ValueTask OnHideAsync(CancellationToken ct)
    protected virtual void OnDispose()

public abstract class ViewModelBase<TArgs> : ViewModelBase
    protected TArgs Args { get; private set; }
```

</details>

```csharp
using LiteFramework.UI.Mvvm;
using UnityEngine;

public sealed class CounterModel : ViewModelBase
{
    public BindableProperty<int> Count { get; } = new(0);
}

public sealed class CounterPanelView : MonoBehaviour, IMvvmView<CounterModel>
{
    public void Bind(CounterModel model) =>
        model.Count.Bind(value => gameObject.name = value.ToString(), model.Scope);

    public void Unbind() { }
}

public static class MvvmExample
{
    public static MvvmControllerFactory Create()
    {
        var factory = new MvvmControllerFactory();
        factory.Register("counter", () => new CounterModel(),
            root => ((GameObject)root).GetComponent<CounterPanelView>());
        return factory;
    }
}
```

## DOTween

`com.liteframework.tween.dotween` 的程序集和命名空间为 `LiteFramework.Tween.Dotween`。`DotweenUiTransitionFactory.Create` 复用根上的 `IUiTransition`，缺少时添加 `DotweenUiTransition`。该组件默认时长 `0.2f`、隐藏缩放系数 `(0.96, 0.96, 1)`、隐藏位移 `(0, -12)`，采用非缩放时间，结束时恢复基准缩放与位置并设置目标透明度。

`AwaitAsync` 用于等待已有 Tween。取消时终止 Tween，并用 `completeOnCancel` 控制终止前是否完成。等待期间 Tween 在完成前被终止会抛出 `OperationCanceledException`。Unity 侧的 Tween 创建、使用及销毁在主线程执行。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`DotweenAwaitExtensions`](../../Packages/com.liteframework.tween.dotween/Runtime/DotweenAwaitExtensions.cs) | 在 Task/ValueTask 流程中等待 DOTween。 |
| [`DotweenUiTransition`](../../Packages/com.liteframework.tween.dotween/Runtime/DotweenUiTransition.cs) | 用 Sequence 实现四种 UI 转场阶段。 |
| [`DotweenUiTransitionFactory`](../../Packages/com.liteframework.tween.dotween/Runtime/DotweenUiTransitionFactory.cs) | 可注入 UGUI 后端的转场工厂。 |

<details>
<summary>查看声明和签名</summary>

```text
public static class DotweenAwaitExtensions
    public static async ValueTask AwaitAsync(this DG.Tweening.Tween tween, CancellationToken ct = default, bool completeOnCancel = false)

public sealed class DotweenUiTransition : MonoBehaviour, IUiTransition
    public async ValueTask PlayAsync(UiTransitionPhase phase, CancellationToken ct)

public static class DotweenUiTransitionFactory
    public static IUiTransition Create(GameObject root)
```

</details>

```csharp
using LiteFramework.Core.Asset;
using LiteFramework.Tween.Dotween;
using LiteFramework.UI.Ugui;
using UnityEngine;

public static class DotweenUiExample
{
    public static UguiViewBackend CreateBackend(IAssetService assets, Canvas canvas) =>
        new UguiViewBackend(assets, canvas,
            defaultTransitionFactory: DotweenUiTransitionFactory.Create);
}
```
