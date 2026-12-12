# L0 Core 与 Unity API

[返回 API 总览](README.md)

- [Core](#core) · [错误与诊断](#错误与诊断) · [启动、作用域与主线程](#启动作用域与主线程) · [资源与场景](#资源与场景) · [时钟、流程与状态机](#时钟流程与状态机) · [消息与命令](#消息与命令) · [文件、序列化与设置](#文件序列化与设置) · [池、缓冲区与校验](#池缓冲区与校验)
- [Unity 宿主和适配器](#unity-宿主和适配器) · [最小宿主示例](#最小宿主示例) · [Editor 资源键生成](#editor-资源键生成) · [Editor 包校验](#editor-包校验)

## Core

`com.liteframework.core` 的程序集为 `LiteFramework.Core`。`noEngineReferences: true`，`references: []`。实现与契约同属 `LiteFramework.Core.<Domain>`，包括位于 `Contracts/` 目录中的接口。继承成员和显式接口实现可按对应基类或接口查找。

## 错误与诊断

`LiteException.Code` 可用于匹配稳定字符串，`Kind` 用于分类。空参数、非法状态和已释放对象通常对应标准 C# 异常。取消遵循 `CancellationToken`，调用代码可捕获 `OperationCanceledException`。

| 错误码 | 来源 | 分类 |
| --- | --- | --- |
| `asset.not-found` | `AssetErrorCodes.NotFound`，资源未找到或类型不符。 | `NotFound` |
| `vfs.not-found` | `VfsErrorCodes.NotFound`，读取的文件或目录不存在。 | `NotFound` |
| `vfs.io-failure` | `VfsErrorCodes.IoFailure`，I/O 失败。 | 权限拒绝为 `PermissionDenied`，其余为 `Unavailable`。 |

### 错误

命名空间 `LiteFramework.Core.Errors`

错误类型可用于适配器向业务报告外部失败。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`ErrorCode`](../../Packages/com.liteframework.core/Runtime/Errors/ErrorCode.cs) | 字符串错误标识，可按值比较。 |
| [`ErrorKind`](../../Packages/com.liteframework.core/Runtime/Errors/ErrorKind.cs) | 外部失败的分类枚举。 |
| [`LiteException`](../../Packages/com.liteframework.core/Runtime/Errors/LiteException.cs) | 携带错误码、分类及可选内层异常。 |

<details>
<summary>查看声明和签名</summary>

```text
public readonly struct ErrorCode : IEquatable<ErrorCode>
    public ErrorCode(string value)
    public string Value { get; }
    public bool Equals(ErrorCode other)
    public override bool Equals(object obj)
    public override int GetHashCode()
    public override string ToString()
    public static bool operator ==(ErrorCode left, ErrorCode right)
    public static bool operator !=(ErrorCode left, ErrorCode right)

public enum ErrorKind
    Unknown, InvalidArgument, NotFound, AlreadyExists, PermissionDenied, Timeout, Unavailable, Cancelled, Internal

public class LiteException : Exception
    public LiteException(ErrorCode code, string message, Exception innerException = null, ErrorKind kind = ErrorKind.Unknown)
    public ErrorCode Code { get; }
    public ErrorKind Kind { get; }
    public override string ToString()
```

</details>

### 日志

命名空间 `LiteFramework.Core.Logging`

先用 `IsEnabled` 判断是否需要构建高成本日志参数。`LoggerFactory` 将日志写入配置的 Sink，`RingBufferLogSink.Snapshot` 返回环形日志快照。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`LoggerFactory`](../../Packages/com.liteframework.core/Runtime/Logging/LoggerFactory.cs) | 应用最低日志级别并向各 Sink 分发。 |
| [`RingBufferLogSink`](../../Packages/com.liteframework.core/Runtime/Logging/RingBufferLogSink.cs) | 固定容量内存日志。 |
| [`LogLevel`](../../Packages/com.liteframework.core/Runtime/Logging/Contracts/ILogger.cs) | 从 Trace 到 Fatal 的日志级别。 |
| [`ILogger`](../../Packages/com.liteframework.core/Runtime/Logging/Contracts/ILogger.cs) | 类别日志入口。 |
| [`ILoggerFactory`](../../Packages/com.liteframework.core/Runtime/Logging/Contracts/ILogger.cs) | 按类别创建日志器。 |
| [`ILogSink`](../../Packages/com.liteframework.core/Runtime/Logging/Contracts/ILogSink.cs) | 写入结构化日志。 |
| [`LogEntry`](../../Packages/com.liteframework.core/Runtime/Logging/Contracts/ILogSink.cs) | 时间、级别、类别、消息和异常。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class LoggerFactory : ILoggerFactory
    public LoggerFactory(IReadOnlyList<ILogSink> sinks, LogLevel minimumLevel = LogLevel.Info, ITimeProvider timeProvider = null, Action<Exception> onSinkError = null)
    public ILogger CreateLogger(string category)

public sealed class RingBufferLogSink : ILogSink
    public RingBufferLogSink(int capacity)
    public void Write(in LogEntry entry)
    public LogEntry[] Snapshot()

public enum LogLevel
    Trace, Debug, Info, Warning, Error, Fatal

public interface ILogger
    bool IsEnabled(LogLevel level)
    void Write(LogLevel level, string message, Exception exception = null)

public interface ILoggerFactory
    ILogger CreateLogger(string category)

public interface ILogSink
    void Write(in LogEntry entry)

public readonly struct LogEntry
    public LogEntry(DateTimeOffset timestamp, LogLevel level, string category, string message, Exception exception)
    public DateTimeOffset Timestamp { get; }
    public LogLevel Level { get; }
    public string Category { get; }
    public string Message { get; }
    public Exception Exception { get; }
```

</details>

## 启动、作用域与主线程

### 启动管线

命名空间 `LiteFramework.Core.Boot`

步骤按注册顺序执行，`Weight` 用于计算进度。`CompletedSteps` 记录本次运行已完成的步骤名。启动失败时由调用方释放已获得的资源。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`BootPipeline`](../../Packages/com.liteframework.core/Runtime/Boot/BootPipeline.cs) | 串行执行启动步骤并报告加权进度。 |
| [`IBootStep`](../../Packages/com.liteframework.core/Runtime/Boot/Contracts/IBootStep.cs) | 启动步骤名、权重与异步执行入口。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class BootPipeline
    public BootPipeline(IReadOnlyList<IBootStep> steps)
    public IReadOnlyList<string> CompletedSteps { get; }
    public async Task RunAsync(IProgress<float> progress = null, CancellationToken ct = default)

public interface IBootStep
    string Name { get; }
    float Weight { get; }
    Task ExecuteAsync(CancellationToken ct)
```

</details>

### 生命周期与组合

命名空间 `LiteFramework.Core.Scope`

`LifetimeScope` 按登记逆序释放，子域与父域取消令牌关联。拥有异步资源时使用 `DisposeAsync`，清理异常可从 `DisposeFailures` 查询。`LifetimeScopeBuilder` 在组合期间解析并缓存依赖，完成后由入口对象持有依赖。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`LifetimeScope`](../../Packages/com.liteframework.core/Runtime/Scope/LifetimeScope.cs) | 取消令牌与资源所有权。同步资源用 Register 或 Own，异步资源用 OwnAsync。 |
| [`LifetimeScopeBuilder`](../../Packages/com.liteframework.core/Runtime/Scope/LifetimeScopeBuilder.cs) | 通过工厂、实例与接口别名装配作用域。 |
| [`IScopeResolver`](../../Packages/com.liteframework.core/Runtime/Scope/Contracts/IScopeResolver.cs) | 在工厂或入口委托内按类型解析依赖。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class LifetimeScope : IDisposable, IAsyncDisposable
    public LifetimeScope(string name, LifetimeScope parent = null, CancellationToken externalCancellationToken = default)
    public string Name { get; }
    public LifetimeScope Parent { get; }
    public CancellationToken Token { get; }
    public int OwnedCount { get; }
    public bool IsDisposed { get; }
    public IReadOnlyList<Exception> DisposeFailures { get; }
    public LifetimeScope CreateChild(string name, CancellationToken externalCancellationToken = default)
    public T Register<T>(T resource) where T : IDisposable
    public void Own(Action dispose)
    public void OwnAsync(IAsyncDisposable resource)
    public void OwnAsync(Func<ValueTask> dispose)
    public void Cancel()
    public void Dispose()
    public ValueTask DisposeAsync()

public sealed class LifetimeScopeBuilder : IScopeResolver
    public LifetimeScopeBuilder(string name, LifetimeScope parent = null, CancellationToken externalCancellationToken = default)
    public LifetimeScopeBuilder Add<T>(Func<IScopeResolver, T> factory) where T : class
    public LifetimeScopeBuilder AddInstance<T>(T instance, bool own = false) where T : class
    public LifetimeScopeBuilder Alias<TService, TImplementation>() where TService : class where TImplementation : class, TService
    public LifetimeScope Build()
    public LifetimeScope Build<TEntry>(Func<IScopeResolver, TEntry> entryFactory, out TEntry entry)

public interface IScopeResolver
    T Get<T>()
```

</details>

### 主线程派发

命名空间 `LiteFramework.Core.Threading`

`MainThreadDispatcher` 以创建线程作为主线程，其他线程可用 `Post` 投递。主线程调用 `Tick` 时按每帧上限执行，Unity 宿主已负责驱动。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`MainThreadDispatcher`](../../Packages/com.liteframework.core/Runtime/Threading/MainThreadDispatcher.cs) | 限制单帧执行数量的派发队列。 |
| [`IMainThreadDispatcher`](../../Packages/com.liteframework.core/Runtime/Threading/Contracts/IMainThreadDispatcher.cs) | 查询主线程身份、投递回调，并继承 ITickable。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class MainThreadDispatcher : IMainThreadDispatcher, IDisposable
    public MainThreadDispatcher(int maxActionsPerTick = 1024, Action<Exception> onError = null)
    public bool IsDisposed { get; }
    public int MaxActionsPerTick { get; }
    public bool IsMainThread { get; }
    public void Post(Action action)
    public void Post<TState>(Action<TState> action, TState state)
    public void Tick(float deltaTime)
    public void Dispose()

public interface IMainThreadDispatcher : ITickable
    bool IsMainThread { get; }
    void Post(Action action)
    void Post<TState>(Action<TState> action, TState state)
```

</details>

## 资源与场景

### 资源

命名空间 `LiteFramework.Core.Asset`

每次成功加载都要释放对应 `AssetLease<T>`。共享协调器合并同键并发加载，最后一个持有者归还后执行卸载。调用方取消自己的等待时，其他等待者可继续。访问已归还租约的 `Asset` 会抛出 `ObjectDisposedException`。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`AssetKey`](../../Packages/com.liteframework.core/Runtime/Asset/Contracts/AssetKey.cs) | 显式构造的资源与场景键，保留原始字符串并按序号区分大小写。 |
| [`AssetLease<T>`](../../Packages/com.liteframework.core/Runtime/Asset/AssetLease.cs) | 持有资源及可选释放回调，可用 using 管理。 |
| [`SharedLoadCoordinator<TKey, TAsset>`](../../Packages/com.liteframework.core/Runtime/Asset/SharedLoadCoordinator.cs) | 按键协调异步加载、引用计数和卸载。 |
| [`AssetErrorCodes`](../../Packages/com.liteframework.core/Runtime/Asset/Contracts/IAssetService.cs) | 资源缺失错误码。 |
| [`IAssetService`](../../Packages/com.liteframework.core/Runtime/Asset/Contracts/IAssetService.cs) | 按键加载引用类型资源，提供租约和可选读取。 |

`AssetKey.From("UI/Panel")` 和 `new AssetKey("UI/Panel")` 都显式创建资源键。传入空或纯空白字符串会抛出 `ArgumentException`。`AssetKey.Empty` 与 `default(AssetKey)` 等价，表示未提供资源键，不能传给加载接口。后端在调用底层 API 时读取 `Value`。

<details>
<summary>查看声明和签名</summary>

```text
public readonly struct AssetKey : IEquatable<AssetKey>, IComparable<AssetKey>
    public AssetKey(string value)
    public static AssetKey From(string value)
    public static AssetKey Empty { get; }
    public string Value { get; }
    public bool IsValid { get; }

public sealed class AssetLease<T> : IDisposable where T : class
    public AssetLease(T asset, Action release = null)
    public bool IsDisposed { get; }
    public T Asset { get; }
    public void Dispose()

public sealed class SharedLoadCoordinator<TKey, TAsset> : IDisposable where TAsset : class
    public SharedLoadCoordinator(Func<TKey, CancellationToken, Task<TAsset>> load, Action<TKey, TAsset> unload, Action<Exception> onCleanupError = null)
    public ValueTask<AssetLease<TAsset>> AcquireAsync(TKey key, CancellationToken ct = default)
    public void Dispose()

public static class AssetErrorCodes
    public static readonly ErrorCode NotFound = new ErrorCode("asset.not-found")

public interface IAssetService
    ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
    ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
    void ReleaseAll()
```

</details>

### 场景

命名空间 `LiteFramework.Core.Scene`

场景寻址使用 `AssetKey`，地址具体含义取决于后端。叠加卸载使用此前由该服务实例加载的场景键。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`ISceneService`](../../Packages/com.liteframework.core/Runtime/Scene/Contracts/ISceneService.cs) | 单场景切换、叠加加载和卸载、整体释放。 |

<details>
<summary>查看声明和签名</summary>

```text
public interface ISceneService
    Task LoadSingleAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default)
    Task LoadAdditiveAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default)
    Task UnloadAdditiveAsync(AssetKey key, CancellationToken ct = default)
    void ReleaseAll()
```

</details>

## 时钟、流程与状态机

### 时钟

命名空间 `LiteFramework.Core.Clock`

`GameClock` 默认 `TimeScale = 1f`、`MaxDelta = 0.1f`、未暂停，按帧先限幅再缩放。`FixedStepClock` 用累积时间推进固定模拟步，可用 `Alpha` 插值。`FakeTimeProvider` 默认从 Unix Epoch 开始，用 `Advance` 手动推进。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`FakeTimeProvider`](../../Packages/com.liteframework.core/Runtime/Clock/FakeTimeProvider.cs) | 用确定性时间驱动测试。 |
| [`FixedStepClock`](../../Packages/com.liteframework.core/Runtime/Clock/FixedStepClock.cs) | 固定步累加器，限制单帧时间和步数。 |
| [`GameClock`](../../Packages/com.liteframework.core/Runtime/Clock/GameClock.cs) | 独立于 Unity 的游戏帧时钟。 |
| [`SystemTimeProvider`](../../Packages/com.liteframework.core/Runtime/Clock/SystemTimeProvider.cs) | 读取系统 UTC 和单调时间戳。 |
| [`ITickable`](../../Packages/com.liteframework.core/Runtime/Clock/Contracts/ITickable.cs) | 帧更新回调。 |
| [`ILateTickable`](../../Packages/com.liteframework.core/Runtime/Clock/Contracts/ITickable.cs) | 帧末更新回调。 |
| [`IFixedTickable`](../../Packages/com.liteframework.core/Runtime/Clock/Contracts/ITickable.cs) | Unity 固定更新回调。 |
| [`ISimulationTickable`](../../Packages/com.liteframework.core/Runtime/Clock/Contracts/ITickable.cs) | 接收模拟固定步长。 |
| [`IGameClock`](../../Packages/com.liteframework.core/Runtime/Clock/Contracts/ITickable.cs) | 可缩放和暂停的帧时钟契约，继承 ITickable。 |
| [`ITimeProvider`](../../Packages/com.liteframework.core/Runtime/Clock/Contracts/ITimeProvider.cs) | UTC、Unix 毫秒时间和单调耗时测量。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class FakeTimeProvider : ITimeProvider
    public FakeTimeProvider(DateTimeOffset? start = null)
    public DateTimeOffset UtcNow { get; }
    public long UnixTimeMilliseconds { get; }
    public long GetTimestamp()
    public TimeSpan GetElapsedTime(long startTimestamp, long endTimestamp)
    public TimeSpan GetElapsedTime(long startTimestamp)
    public void Advance(TimeSpan elapsed)

public sealed class FixedStepClock
    public float FixedDt { get; }
    public float MaxFrameDt { get; }
    public int MaxStepsPerFrame { get; }
    public float Accumulator { get; }
    public float Alpha { get; }
    public long TotalSteps { get; private set; }
    public FixedStepClock(float fixedDt = 1f / 60f, float maxFrameDt = 0.25f, int maxStepsPerFrame = 8)
    public int Advance(float rawDeltaTime)
    public int Advance(float rawDeltaTime, Action<float> onStep)
    public void Reset()

public sealed class GameClock : IGameClock
    public float TimeScale { get; set; }
    public float MaxDelta { get; set; }
    public bool Paused { get; set; }
    public double TotalSeconds { get; private set; }
    public float DeltaSeconds { get; private set; }
    public float UnscaledDeltaSeconds { get; private set; }
    public void Tick(float deltaTime)

public sealed class SystemTimeProvider : ITimeProvider
    public DateTimeOffset UtcNow { get; }
    public long UnixTimeMilliseconds { get; }
    public long GetTimestamp()
    public TimeSpan GetElapsedTime(long startTimestamp, long endTimestamp)
    public TimeSpan GetElapsedTime(long startTimestamp)

public interface ITickable
    void Tick(float deltaTime)

public interface ILateTickable
    void LateTick(float deltaTime)

public interface IFixedTickable
    void FixedTick(float deltaTime)

public interface ISimulationTickable
    void Tick(float fixedDt)

public interface IGameClock : ITickable
    double TotalSeconds { get; }
    float DeltaSeconds { get; }
    float UnscaledDeltaSeconds { get; }
    float TimeScale { get; set; }
    float MaxDelta { get; set; }
    bool Paused { get; set; }

public interface ITimeProvider
    DateTimeOffset UtcNow { get; }
    long UnixTimeMilliseconds { get; }
    long GetTimestamp()
    TimeSpan GetElapsedTime(long startTimestamp, long endTimestamp)
    TimeSpan GetElapsedTime(long startTimestamp)
```

</details>

### 异步流程

命名空间 `LiteFramework.Core.Flow`

用于启动、登录、进入主界面等应用流程。应用显式登记流程并串行等待转换。读取 `CurrentId` 前可通过 `HasCurrentFlow` 确认有活动流程。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`FlowMachine<TId>`](../../Packages/com.liteframework.core/Runtime/Flow/FlowMachine.cs) | 管理异步进入、退出与停止。 |
| [`IFlow<TId>`](../../Packages/com.liteframework.core/Runtime/Flow/Contracts/IFlow.cs) | 定义流程标识及进入、退出回调。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class FlowMachine<TId>
    public FlowMachine(IEnumerable<IFlow<TId>> flows)
    public bool HasCurrentFlow { get; }
    public TId CurrentId { get; }
    public async ValueTask TransitionAsync(TId targetId, CancellationToken ct = default)
    public async ValueTask StopAsync(CancellationToken ct = default)

public interface IFlow<TId>
    TId Id { get; }
    ValueTask OnEnterAsync(CancellationToken ct)
    ValueTask OnExitAsync(CancellationToken ct)
```

</details>

### 同步状态机

命名空间 `LiteFramework.Core.Fsm`

先登记状态再 `Start`，随后在模拟步调用 `Tick`。平面状态机提供普通、完成和强制转换。分层状态机另外支持父状态、默认子状态、活跃分支查询及从叶向父传播的结构体事件。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`HierarchicalStateMachine<TContext>`](../../Packages/com.liteframework.core/Runtime/Fsm/HierarchicalStateMachine.cs) | 以活动分支及当前叶状态组织同步模拟。 |
| [`StateId`](../../Packages/com.liteframework.core/Runtime/Fsm/StateId.cs) | 整数状态标识。 |
| [`StateMachine<TContext>`](../../Packages/com.liteframework.core/Runtime/Fsm/StateMachine.cs) | 基于单一活动状态的同步模拟。 |
| [`IState<in TContext>`](../../Packages/com.liteframework.core/Runtime/Fsm/Contracts/IState.cs) | 定义标识、优先级、终止属性、转换守卫和状态回调。 |
| [`IStateEventHandler<in TContext, TEvent>`](../../Packages/com.liteframework.core/Runtime/Fsm/Contracts/IState.cs) | 返回是否消耗结构体事件。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class HierarchicalStateMachine<TContext> : ISimulationTickable where TContext : class
    public IState<TContext> CurrentLeaf { get; }
    public StateId CurrentLeafId { get; }
    public bool IsStarted { get; }
    public int MaxTransitionsPerTick { get; }
    public int MaxDepth { get; }
    public HierarchicalStateMachine( TContext context, int maxTransitionsPerTick = 8, int maxDepth = 16, int initialCapacity = 16)
    public void RegisterState( IState<TContext> state, StateId? parentId = null, StateId? defaultChildId = null)
    public void Start(StateId initialStateId)
    public bool RequestTransition(StateId targetId, bool force = false)
    public void Tick(float fixedDt)
    public bool DispatchEvent<TEvent>(in TEvent evt) where TEvent : struct
    public bool IsInState(StateId stateId)

public readonly struct StateId : IEquatable<StateId>
    public readonly int Value
    public StateId(int value)
    public bool Equals(StateId other)
    public override bool Equals(object obj)
    public override int GetHashCode()
    public override string ToString()
    public static bool operator ==(StateId left, StateId right)
    public static bool operator !=(StateId left, StateId right)

public sealed class StateMachine<TContext> : ISimulationTickable where TContext : class
    public IState<TContext> CurrentState { get; }
    public StateId CurrentStateId { get; }
    public bool IsStarted { get; }
    public int MaxTransitionsPerTick { get; }
    public StateMachine(TContext context, int maxTransitionsPerTick = 8, int initialCapacity = 8)
    public void RegisterState(IState<TContext> state)
    public void Start(StateId initialStateId)
    public bool RequestTransition(StateId targetId)
    public bool CompleteTo(StateId targetId)
    public bool ForceTransition(StateId targetId)
    public void Tick(float fixedDt)

public interface IState<in TContext>
    StateId Id { get; }
    int Priority { get; }
    bool IsTerminal { get; }
    bool CanEnter(TContext context)
    bool CanExit(TContext context)
    void OnEnter(TContext context)
    void OnTick(TContext context, float fixedDt)
    void OnExit(TContext context)

public interface IStateEventHandler<in TContext, TEvent> where TEvent : struct
    bool OnEvent(TContext context, in TEvent message)
```

</details>

### 推进固定模拟步

```csharp
using LiteFramework.Core.Clock;

public sealed class SimulationDriver : ITickable
{
    private readonly FixedStepClock clock = new();
    private readonly System.Action<float> step;

    public SimulationDriver(ISimulationTickable simulation) => step = simulation.Tick;

    public float Alpha => clock.Alpha;

    public void Tick(float deltaTime) => clock.Advance(deltaTime, step);
}
```

## 消息与命令

### 事件

命名空间 `LiteFramework.Core.Event`

`Publish` 同步分发同类型消息。释放订阅返回的 `IDisposable` 即可退订。订阅回调异常可交给构造时提供的处理器。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`EventBus`](../../Packages/com.liteframework.core/Runtime/Event/EventBus.cs) | 按消息类型订阅与发布。 |
| [`EventHandler<T>`](../../Packages/com.liteframework.core/Runtime/Event/Contracts/IEventBus.cs) | 以 in 参数接收消息。 |
| [`IEventBus`](../../Packages/com.liteframework.core/Runtime/Event/Contracts/IEventBus.cs) | 可释放的事件总线。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class EventBus : IEventBus
    public EventBus(Action<Exception> onError = null)
    public IDisposable Subscribe<T>(EventHandler<T> handler)
    public void Publish<T>(in T message)
    public void Dispose()

public delegate void EventHandler<T>(in T message);

public interface IEventBus : IDisposable
    IDisposable Subscribe<T>(EventHandler<T> handler)
    void Publish<T>(in T message)
```

</details>

### 命令

命名空间 `LiteFramework.Core.Command`

每种命令类型注册一个处理器，释放注册令牌即可解除注册。`SendAsync` 可使用同步或异步处理器，`Send` 要求同步处理器。业务结果由 `CommandResult.Ok` 和 `Detail` 表达。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`CommandBus`](../../Packages/com.liteframework.core/Runtime/Command/CommandBus.cs) | 同步或异步向已注册处理器发送命令。 |
| [`ICommand`](../../Packages/com.liteframework.core/Runtime/Command/Contracts/ICommand.cs) | 命令标记接口。 |
| [`ICommandHandler<TCommand>`](../../Packages/com.liteframework.core/Runtime/Command/Contracts/ICommand.cs) | 同步命令处理器。 |
| [`IAsyncCommandHandler<TCommand>`](../../Packages/com.liteframework.core/Runtime/Command/Contracts/ICommand.cs) | 异步命令处理器。 |
| [`CommandResult`](../../Packages/com.liteframework.core/Runtime/Command/Contracts/ICommand.cs) | 命令成功或失败及可选详情。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class CommandBus : IDisposable
    public IDisposable Register<TCommand>(ICommandHandler<TCommand> handler) where TCommand : ICommand
    public IDisposable RegisterAsync<TCommand>(IAsyncCommandHandler<TCommand> handler) where TCommand : ICommand
    public CommandResult Send<TCommand>(in TCommand command) where TCommand : ICommand
    public ValueTask<CommandResult> SendAsync<TCommand>(in TCommand command, CancellationToken ct = default) where TCommand : ICommand
    public bool HasHandler<TCommand>() where TCommand : ICommand
    public void Dispose()

public interface ICommand

public interface ICommandHandler<TCommand> where TCommand : ICommand
    CommandResult Execute(in TCommand command)

public interface IAsyncCommandHandler<TCommand> where TCommand : ICommand
    ValueTask<CommandResult> ExecuteAsync(in TCommand command, CancellationToken ct)

public readonly struct CommandResult
    public bool Ok { get; }
    public string Detail { get; }
    public static CommandResult Success(string detail = null)
    public static CommandResult Fail(string detail)
```

</details>

### 订阅与发布事件

```csharp
using System;
using LiteFramework.Core.Event;

public static class ScoreEvents
{
    public static IDisposable Subscribe(IEventBus bus, Action<int> showScore) =>
        bus.Subscribe<int>((in int score) => showScore(score));

    public static void Publish(IEventBus bus, int score) => bus.Publish(in score);
}
```

## 文件、序列化与设置

### 虚拟文件系统

命名空间 `LiteFramework.Core.Vfs`

文件操作使用受根目录限制的相对路径。`SafeRelativePath` 规范化分隔符并验证路径段，拒绝路径穿越、盘符和保留设备名等非法输入。写入通过临时文件提交，文件系统不支持 `File.Replace` 时会删除目标并移动临时文件，底层 I/O 错误仍以 `VfsErrorCodes.IoFailure` 包装。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`LocalVirtualFileSystem`](../../Packages/com.liteframework.core/Runtime/Vfs/LocalVirtualFileSystem.cs) | 本地文件系统实现，同时提供空间探测。 |
| [`SafeRelativePath`](../../Packages/com.liteframework.core/Runtime/Vfs/SafeRelativePath.cs) | 构造时验证并保存规范化相对路径。 |
| [`VfsErrorCodes`](../../Packages/com.liteframework.core/Runtime/Vfs/Contracts/IVirtualFileSystem.cs) | VFS 缺失与 I/O 失败错误码。 |
| [`IPathProvider`](../../Packages/com.liteframework.core/Runtime/Vfs/Contracts/IVirtualFileSystem.cs) | 为文件系统提供根目录。 |
| [`IDiskSpaceProbe`](../../Packages/com.liteframework.core/Runtime/Vfs/Contracts/IVirtualFileSystem.cs) | 查询可用字节数。 |
| [`IVirtualFileSystem`](../../Packages/com.liteframework.core/Runtime/Vfs/Contracts/IVirtualFileSystem.cs) | 字节、文本、枚举、目录与删除操作。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class LocalVirtualFileSystem : IVirtualFileSystem, IDiskSpaceProbe, IDisposable
    public LocalVirtualFileSystem(IPathProvider provider, ILogger logger = null)
    public long AvailableBytes { get; }
    public bool FileExists(string path)
    public bool DirectoryExists(string path)
    public void CreateDirectory(string path)
    public byte[] ReadBytes(string path)
    public string ReadText(string path)
    public async ValueTask<byte[]> ReadBytesAsync(string path, CancellationToken ct = default)
    public async ValueTask<string> ReadTextAsync(string path, CancellationToken ct = default)
    public void WriteText(string path, string text)
    public Task WriteTextAsync(string path, string text, CancellationToken ct = default)
    public void WriteBytes(string path, byte[] bytes)
    public async Task WriteBytesAsync(string path, byte[] bytes, CancellationToken ct = default)
    public IReadOnlyList<string> EnumerateFiles(string path, string searchPattern = "*")
    public bool DeleteFile(string path)
    public bool DeleteDirectory(string path, bool recursive = false)
    public void Dispose()

public readonly struct SafeRelativePath
    public SafeRelativePath(string value)
    public string Value { get; }
    public override string ToString()

public static class VfsErrorCodes
    public static readonly ErrorCode NotFound = new ErrorCode("vfs.not-found")
    public static readonly ErrorCode IoFailure = new ErrorCode("vfs.io-failure")

public interface IPathProvider
    string RootPath { get; }

public interface IDiskSpaceProbe
    long AvailableBytes { get; }

public interface IVirtualFileSystem
    bool FileExists(string path)
    byte[] ReadBytes(string path)
    void WriteBytes(string path, byte[] bytes)
    string ReadText(string path)
    void WriteText(string path, string text)
    ValueTask<byte[]> ReadBytesAsync(string path, CancellationToken ct = default)
    Task WriteBytesAsync(string path, byte[] bytes, CancellationToken ct = default)
    ValueTask<string> ReadTextAsync(string path, CancellationToken ct = default)
    Task WriteTextAsync(string path, string text, CancellationToken ct = default)
    IReadOnlyList<string> EnumerateFiles(string path, string searchPattern = "*")
    bool DeleteFile(string path)
    void CreateDirectory(string path)
    bool DirectoryExists(string path)
    bool DeleteDirectory(string path, bool recursive = false)
```

</details>

### 序列化

命名空间 `LiteFramework.Core.Serialization`

应用注入序列化器。JSON 扩展在文件缺失时返回 `fallback` 或 `false`，其他 I/O 或反序列化异常传给调用方。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`VfsSerializationExtensions`](../../Packages/com.liteframework.core/Runtime/Serialization/VfsSerializationExtensions.cs) | 基于 VFS 和文本序列化器读写 JSON。 |
| [`ITextSerializer`](../../Packages/com.liteframework.core/Runtime/Serialization/Contracts/ISerializer.cs) | 泛型对象与文本的双向转换。 |
| [`IBinarySerializer`](../../Packages/com.liteframework.core/Runtime/Serialization/Contracts/ISerializer.cs) | 泛型对象与字节数组的双向转换。 |

<details>
<summary>查看声明和签名</summary>

```text
public static class VfsSerializationExtensions
    public static T ReadJson<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, T fallback = default)
    public static void WriteJson<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, T value)
    public static bool TryReadJson<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, out T value)
    public static async ValueTask<T> ReadJsonAsync<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, T fallback = default, CancellationToken ct = default)
    public static Task WriteJsonAsync<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, T value, CancellationToken ct = default)
    public static async ValueTask<(bool Found, T Value)> TryReadJsonAsync<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, CancellationToken ct = default)

public interface ITextSerializer
    string Serialize<T>(T value)
    T Deserialize<T>(string text)

public interface IBinarySerializer
    byte[] Serialize<T>(T value)
    T Deserialize<T>(byte[] bytes)
```

</details>

### 设置

命名空间 `LiteFramework.Core.Settings`

使用 `Get<T>` 按键声明设置及默认值。同一个键须使用相同类型。`Changed` 可订阅值变化，`SaveIfDirty` 系列适用于按需保存。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`SettingService`](../../Packages/com.liteframework.core/Runtime/Settings/SettingService.cs) | 通过 VFS 与文本序列化器持久化，默认文件为 settings.json。 |
| [`ISetting<T>`](../../Packages/com.liteframework.core/Runtime/Settings/Contracts/ISettingService.cs) | 带键、值和变更通知的单个设置项。 |
| [`ISettingService`](../../Packages/com.liteframework.core/Runtime/Settings/Contracts/ISettingService.cs) | 按键取值、加载、保存与脏标记契约。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class SettingService : ISettingService, IDisposable
    public SettingService(IVirtualFileSystem files, ITextSerializer serializer, ILogger logger = null, string filePath = "settings.json")
    public bool IsDirty { get; }
    public ISetting<T> Get<T>(string key, T defaultValue = default)
    public void Load()
    public async Task LoadAsync(CancellationToken ct = default)
    public void Save()
    public void SaveIfDirty()
    public Task SaveAsync(CancellationToken ct = default)
    public Task SaveIfDirtyAsync(CancellationToken ct = default)
    public void Dispose()

public interface ISetting<T>
    string Key { get; }
    T Value { get; set; }
    event Action<T> Changed

public interface ISettingService
    bool IsDirty { get; }
    ISetting<T> Get<T>(string key, T defaultValue = default)
    void Load()
    Task LoadAsync(CancellationToken ct = default)
    void Save()
    Task SaveAsync(CancellationToken ct = default)
    void SaveIfDirty()
    Task SaveIfDirtyAsync(CancellationToken ct = default)
```

</details>

### 存档

命名空间 `LiteFramework.Core.Save`

应用可按业务存档格式实现此契约。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`ISaveStore`](../../Packages/com.liteframework.core/Runtime/Save/Contracts/ISaveStore.cs) | 按键读取字节、原子写入与删除存档。 |

<details>
<summary>查看声明和签名</summary>

```text
public interface ISaveStore
    ValueTask<byte[]> ReadAsync(string key, CancellationToken ct = default)
    Task WriteAtomicAsync(string key, byte[] data, CancellationToken ct = default)
    Task DeleteAsync(string key, CancellationToken ct = default)
```

</details>

### 读写本地设置

应用提供 `ITextSerializer`，Unity 的持久化目录由 `UnityPathProvider` 注入。设置键在读取前声明，保存时仅写入有变化的快照。

```csharp
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Serialization;
using LiteFramework.Core.Settings;
using LiteFramework.Core.Vfs;
using LiteFramework.Unity.Vfs;

public static class LocalSettingsExample
{
    public static async Task SetLanguageAsync(ITextSerializer serializer, string language,
        CancellationToken ct)
    {
        using var files = new LocalVirtualFileSystem(new UnityPathProvider("Profile"));
        using var settings = new SettingService(files, serializer);
        var setting = settings.Get("language", "zh-CN");
        await settings.LoadAsync(ct);
        setting.Value = language;
        await settings.SaveIfDirtyAsync(ct);
    }
}
```

## 池、缓冲区与校验

### 对象池

命名空间 `LiteFramework.Core.Pool`

用 `Rent` 取得可归还的结构体租约，或成对调用 `Acquire` 和 `Release`。`maxIdle` 限制闲置数量。避免复制租约后分开归还。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`ObjectPool<T>`](../../Packages/com.liteframework.core/Runtime/Pool/ObjectPool.cs) | 可配置获取、归还、销毁回调及闲置上限。 |
| [`PooledObject<T>`](../../Packages/com.liteframework.core/Runtime/Pool/PooledObject.cs) | 访问 Value，释放时归还实例。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class ObjectPool<T> : IDisposable where T : class
    public ObjectPool(Func<T> create, Action<T> onGet = null, Action<T> onRelease = null, Action<T> onDestroy = null, int maxIdle = 64, Func<T, bool> validateOnAcquire = null, bool diagnoseDoubleRelease = false)
    public int UnusedCount { get; }
    public void Prewarm(int count)
    public T Acquire()
    public PooledObject<T> Rent()
    public void Release(T obj)
    public void Clear()
    public void Dispose()

public readonly struct PooledObject<T> : IDisposable where T : class
    public T Value { get; }
    public void Dispose()
```

</details>

### 环形缓冲区

命名空间 `LiteFramework.Core.Buffers`

容量固定，写满后覆盖最旧元素。逻辑索引从最旧元素开始，支持只读引用访问。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`RingBuffer<T>`](../../Packages/com.liteframework.core/Runtime/Buffers/RingBuffer.cs) | 定长环形缓冲区。 |
| [`RingBuffer.Enumerator`](../../Packages/com.liteframework.core/Runtime/Buffers/RingBuffer.cs) | 按逻辑顺序枚举缓冲区元素。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class RingBuffer<T>
    public int Capacity { get; }
    public int Count { get; private set; }
    public bool IsEmpty { get; }
    public bool IsFull { get; }
    public RingBuffer(int capacity)
    public void Push(in T item)
    public ref readonly T GetRef(int logicalIndex)
    public T this[int logicalIndex] { get; }
    public ref readonly T Oldest()
    public ref readonly T Newest()
    public void Clear()
    public void CopyTo(Span<T> destination)
    public Enumerator GetEnumerator()

public struct Enumerator
    public bool MoveNext()
    public ref readonly T Current { get; }
```

</details>

### 数值校验

命名空间 `LiteFramework.Core.Utils`

用于参数守卫，非法值抛出 `ArgumentOutOfRangeException`。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`Guard`](../../Packages/com.liteframework.core/Runtime/Utils/Guard.cs) | 校验浮点数有限且非负或为正，返回原值。 |

<details>
<summary>查看声明和签名</summary>

```text
public static class Guard
    public static float NonNegativeFinite(float value, string name)
    public static float PositiveFinite(float value, string name)
```

</details>

## Unity 宿主和适配器

`com.liteframework.unity` 的运行时程序集为 `LiteFramework.Unity`。下列命名空间均以 `LiteFramework.Unity.` 开头。

| 命名空间 | API | 用途 |
| --- | --- | --- |
| `Host` | `AppHostBase`、`AppHostContext` | `ConfigureBoot` 配置资源、步骤及帧回调。`Awake` 开始启动。`Update` 驱动时钟和派发器，业务帧回调在启动成功后执行，使用 Unity 非缩放时间。`ShutdownAsync` 可重复等待，先取消并等待启动，再释放根域。 |
| `Asset` | `ResourcesAssetService` | 键为 `Resources` 相对地址，通常省略扩展名。`T` 须派生自 `UnityEngine.Object`。`ReleaseAll` 关闭加载协调器。 |
| `Scene` | `UnitySceneService` | 通过 Build Settings 中的完整路径或无歧义场景名加载。`ReleaseAll` 关闭服务并发起可卸载的已跟踪叠加场景的卸载。 |
| `Pool` | `GameObjectPool` | 持有 Prefab 租约。归还对象必须来自同一池，释放池时销毁实例并归还租约。 |
| `Logging` | `UnityLogSink` | 把 Core 日志写入 Unity Console。 |
| `Vfs` | `UnityPathProvider` | 使用 `Application.persistentDataPath`，可指定安全相对子目录。 |

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`ResourcesAssetService`](../../Packages/com.liteframework.unity/Runtime/Asset/ResourcesAssetService.cs) | Unity Resources 资源适配器。 |
| [`AppHostContext`](../../Packages/com.liteframework.unity/Runtime/Host/AppHostBase.cs) | 提供根域及启动、帧回调注册入口。 |
| [`AppHostBase`](../../Packages/com.liteframework.unity/Runtime/Host/AppHostBase.cs) | 带执行顺序 -1000 的 MonoBehaviour 宿主。 |
| [`UnityLogSink`](../../Packages/com.liteframework.unity/Runtime/Logging/UnityLogSink.cs) | Core 日志的 Unity 输出。 |
| [`GameObjectPool`](../../Packages/com.liteframework.unity/Runtime/Pool/GameObjectPool.cs) | Unity 实例池和 Prefab 租约所有者。 |
| [`UnitySceneService`](../../Packages/com.liteframework.unity/Runtime/Scene/UnitySceneService.cs) | Unity Build Settings 场景适配器。 |
| [`UnityPathProvider`](../../Packages/com.liteframework.unity/Runtime/Vfs/UnityPathProvider.cs) | Unity 持久化路径提供器。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class ResourcesAssetService : IAssetService, IDisposable
    public ResourcesAssetService()
    public async ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
    public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
    public void ReleaseAll()
    public void Dispose()

public sealed class AppHostContext
    public LifetimeScope Lifetime { get; }
    public void AddBootStep(IBootStep step)
    public void AddTickable(ITickable tickable)
    public void AddLateTickable(ILateTickable tickable)
    public void AddFixedTickable(IFixedTickable tickable)

public abstract class AppHostBase : MonoBehaviour
    public GameClock Clock { get; } = new()
    public MainThreadDispatcher Dispatcher { get; private set; }
    public bool IsStarted { get; private set; }
    public bool IsClosing { get; }
    protected abstract void ConfigureBoot(AppHostContext context)
    protected virtual void Awake()
    protected virtual void Update()
    protected virtual void LateUpdate()
    protected virtual void FixedUpdate()
    protected virtual void OnApplicationQuit()
    protected virtual void OnDestroy()
    public Task ShutdownAsync()

public sealed class UnityLogSink : ILogSink
    public void Write(in LogEntry entry)

public sealed class GameObjectPool : IDisposable
    public GameObjectPool(AssetLease<GameObject> prefab, Transform parent = null, int maxSize = 64, Action<GameObject> onRent = null, Action<GameObject> onReturn = null)
    public int AvailableCount { get; }
    public int LeasedCount { get; }
    public void Prewarm(int count)
    public GameObject Rent()
    public GameObject Rent(Vector3 position, Quaternion rotation, Transform parent = null)
    public void Return(GameObject instance)
    public void Dispose()

public sealed class UnitySceneService : ISceneService, IDisposable
    public Task LoadSingleAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default)
    public Task LoadAdditiveAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default)
    public async Task UnloadAdditiveAsync(AssetKey key, CancellationToken ct = default)
    public void ReleaseAll()
    public void Dispose()

public sealed class UnityPathProvider : IPathProvider
    public UnityPathProvider(string subdirectory = null)
    public string RootPath { get; }
```

</details>

### 最小宿主示例

将组件挂到场景对象，传入一个 `Resources` Prefab 地址。`GameObjectPool` 接管 Prefab 租约。先将租约登记到作用域可覆盖建池失败，成功关停时按池、租约、资源服务的顺序释放，租约可重复释放。

```csharp
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Boot;
using LiteFramework.Core.Scope;
using LiteFramework.Unity.Asset;
using LiteFramework.Unity.Host;
using LiteFramework.Unity.Pool;
using UnityEngine;

public sealed class ResourcesExampleHost : AppHostBase
{
    [SerializeField] private string prefabAddress = "MinimalApp/BootstrapCube";

    protected override void ConfigureBoot(AppHostContext context)
    {
        var assets = context.Lifetime.Register(new ResourcesAssetService());
        context.AddBootStep(new WarmPool(context.Lifetime, assets, new AssetKey(prefabAddress)));
    }

    private sealed class WarmPool : IBootStep
    {
        private readonly LifetimeScope scope;
        private readonly IAssetService assets;
        private readonly AssetKey key;

        public WarmPool(LifetimeScope scope, IAssetService assets, AssetKey key)
        {
            this.scope = scope;
            this.assets = assets;
            this.key = key;
        }

        public string Name => "预热对象池";
        public float Weight => 1f;

        public async Task ExecuteAsync(CancellationToken ct)
        {
            var lease = scope.Register(await assets.LoadAsync<GameObject>(key, ct));
            var pool = scope.Register(new GameObjectPool(lease));
            pool.Prewarm(1);
        }
    }
}
```

## Editor 资源键生成

在 Unity 菜单执行 `LiteFramework/Assets/Generate AssetKeys (Resources)`，将 `Assets` 中的 Resources 资源生成到 `Assets/Scripts/Generated/AssetKeys.g.cs`，默认命名空间为 `LiteFramework.Generated`。生成按 Resources 下的一级子目录分组，直接位于 Resources 目录下的资源归入 `Root`。例如，`Assets/Game/Resources/UI/Panel.prefab` 生成 `AssetKeys.UI.Panel`，地址为 `UI/Panel`，可直接传给 `IAssetService.LoadAsync<GameObject>`。

资源增删或重命名后重新执行菜单。生成器按序号比较排序，对名称做 C# 标识符清洗，并为重名添加后缀。只有生成内容发生变化时才写盘。Resources 和 [YooAsset 菜单](L1_ASSET_AND_HOTUPDATE.md#editor-生成-yooasset-资源键) 使用同一默认输出文件，后执行的生成会覆盖它。

自定义 Editor 工具可引用 `LiteFramework.Unity.Editor`，将 `AssetKeyEntry` 序列传给 `AssetKeyCodeGenerator.Generate` 获取源码，或调用 `WriteIfChanged` 写入文件。通过 `AssetKeyGeneratorOptions` 可指定 `Namespace`、`ClassName` 和 `OutputPath`，为不同资源源生成独立文件和类型。

## Editor 包校验

程序集 `LiteFramework.Unity.Editor`。菜单 `LiteFramework/Architecture/Validate Packages` 检查工程包和资产目录，并将结果写入 Unity Console。Editor 代码也可调用 `PackageArchitectureValidator.Validate` 获取结构化报告。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`PackageArchitectureValidator`](../../Packages/com.liteframework.unity/Editor/PackageArchitectureValidator.cs) | 命名空间 `LiteFramework.Editor.Validation`，按给定 Packages 与 Assets 根目录检查架构。 |
| [`PackageValidationMenu`](../../Packages/com.liteframework.unity/Editor/PackageValidationMenu.cs) | 命名空间 `LiteFramework.Editor`，提供菜单入口。 |
| [`ValidationSeverity`](../../Packages/com.liteframework.unity/Editor/ValidationReport.cs) | 命名空间 `LiteFramework.Editor.Validation`，检查结果等级。 |
| [`ValidationEntry`](../../Packages/com.liteframework.unity/Editor/ValidationReport.cs) | 命名空间 `LiteFramework.Editor.Validation`，一条检查结果。 |
| [`ValidationReport`](../../Packages/com.liteframework.unity/Editor/ValidationReport.cs) | 命名空间 `LiteFramework.Editor.Validation`，汇总条目、计数及文本报告。 |

<details>
<summary>查看声明和签名</summary>

```text
public static class PackageArchitectureValidator
    public static ValidationReport Validate(string packagesRoot, string assetsRoot)

public static class PackageValidationMenu
    public static void ValidatePackages()

public enum ValidationSeverity
    Pass, Warning, Error

public sealed class ValidationEntry
    public ValidationEntry(ValidationSeverity severity, string scope, string message)
    public ValidationSeverity Severity { get; }
    public string Scope { get; }
    public string Message { get; }

public sealed class ValidationReport
    public IReadOnlyList<ValidationEntry> Entries { get; }
    public int PassCount { get; private set; }
    public int WarningCount { get; private set; }
    public int ErrorCount { get; private set; }
    public bool Success { get; }
    public void Pass(string scope, string message)
    public void Warn(string scope, string message)
    public void Error(string scope, string message)
    public string BuildSummary(string title)
```

</details>
