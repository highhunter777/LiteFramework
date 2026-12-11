# LiteFramework Core 逐模块评审与重构清单

日期：2026-12-11  
目标：按主流工程实现（.NET 8 BCL、Serilog/ZLogger、Unity/Godot/Unreal、gRPC 等）逐一评审 `com.liteframework.core` 现有模块，去伪存真，形成清晰的 **留 / 改 / 砍** 重构依据（全部评审完再统一动手改造）。

---

## Round 1：Diagnostics / Clock / Errors（已确认）

### 1. `Diagnostics`
- **砍掉**：`IModuleStats`（彻底从 `IGameClock`、`ITimelineRunner`、`FlowMachine` 等核心接口摘除，不再污染领域接口）、`DiagnosticsDefaults`（产品常量）。
- **移出 Core**：`StructuredLogSink` 移出 `Core`（避免直连 `new Thread` + `System.IO.StreamWriter` 破坏 WebGL 跨平台，后续按需做成独立桌面/移动文件日志 Sink）；`JsonText` 移至 `Utils/` 或随文件日志 Sink 移走。
- **留存/重写**：仅保留跨平台、零引擎依赖的轻量诊断原语（如 `Guard` 参数/状态守卫；若需导出诊断包，改注入 `IVirtualFileSystem`，不直调 `System.IO.File`）。

### 2. `Clock`
- **升级 `ITimeProvider`**：对标 .NET 8 `TimeProvider`，统一抽象墙钟（`UtcNow` / `UnixTimeMilliseconds`）与单调时间戳（`GetTimestamp` / `GetElapsedTime`），提供默认 `SystemTimeProvider` 与可手动 `Advance()` 的测试假时钟。
- **精简并修好 `GameClock`**：去掉 `IModuleStats` 与 `WorldClock`/`UIClock` 空壳子类；累计时间改 `double TotalSeconds`（保留 `float DeltaSeconds` / `float UnscaledDeltaSeconds`）；入口统一校验 `NaN`/负数/`MaxDelta` 与 `TimeScale >= 0`；`ITickable` 独立抽离，不寄生在 `GameClock.cs`。
- **砍掉 `GameTimelineRunner`**：移除 361 行半成品时间轴；按需以极简 `TimerScheduler`（支持延迟、周期、取消、绑定 `IGameClock`）替代。

### 3. `Errors`
- **保留并微调**：`ErrorCode`（`readonly struct` 值语义）+ `LiteException`（输出/格式化自动带上 `[Code]`）。
- **重构 `ErrorKind`**：对标 gRPC `StatusCode` 改为通用技术错误类别（`Unknown / InvalidArgument / NotFound / AlreadyExists / PermissionDenied / Timeout / Unavailable / Cancelled / Internal`），去掉“回登录/清缓存/提示更新”等单项目弹窗策略耦合；恢复策略映射交由上层 `Recovery` 或业务层处理。


## Round 2：Logging / Event / Scope / Pool（已确认）

### 1. Logging（`Log.cs`, `LogService.cs`）— 大改
- **对标**：`Microsoft.Extensions.Logging` / Serilog / ZLogger
- **问题**：
  - `LogLevel` 缺失 `Trace`、`Debug`。
  - `Log.For(category)` 每次调用均 `new TraceLogger()` 产生分配且未接全局工厂。
  - `ILog` 为上帝接口，混杂日志写入、作用域、环形缓冲审计、上下文绑定与可变配置。
  - 输出拆分为单播 `ILogWriter` 与单播 `ILogSink` 双轨制；硬编码引用 `DiagnosticsDefaults.AuditRingCapacity`；使用 `Environment.TickCount`；`ErrorCount++` 位于锁外不线程安全；生产类暴露 `ResetForTesting()`。
- **决策**：
  - 拆分为 `ILogger`（6 级：`Trace/Debug/Info/Warning/Error/Fatal`）+ `ILoggerFactory`（按 category 缓存实例）+ 多播 `IReadOnlyList<ILogSink>`。
  - 移除 `ILogWriter` 双轨制、`DiagnosticsDefaults` 耦合、`ResetForTesting()` 与 `Environment.TickCount`；环形审计按需拆成独立 `RingBufferLogSink`。

### 2. Event（`EventBus.cs`）— 中改
- **对标**：MessagePipe / R3 / Prism `EventAggregator`
- **问题**：
  - 按 `class`/`struct` 人为拆成两张字典与两套 API（`Subscribe/Publish` vs `SubscribeSignal/PublishSignal`）。
  - `EventSubscription.Dispose()` 缺失 `EnsureMainThread()` 检查。
  - 重入与单监听器异常隔离策略未在契约层钉死。
- **决策**：
  - 合并为单一泛型 API `Subscribe<T>` / `Publish<T>(in T)`，零装箱兼容 `struct` 与 `class`，移除 `Signal` 重复命名。
  - 补齐 `EventSubscription.Dispose()` 的线程校验，并明确重入与异常隔离契约及单测。

### 3. Scope（`LifetimeScope.cs`）— 留核心、拆职责
- **对标**：VContainer / R3 `DisposableBag`
- **问题**：
  - 单文件混杂轻量生命周期容器与迷你 DI（`LifetimeScopeBuilder` / `IScopeResolver`），后续接入 VContainer 易职责重叠。
  - 缺失 `IAsyncDisposable`，导致 `Boot/ShutdownStack` 重复实现 LIFO 释放。
  - 构造函数禁止同时传入 `parent` 与 `externalCancellationToken`；`Register<T>` 线性查重、`Dispose()` 额外拷贝列表。
- **决策**：
  - 保留 `LifetimeScope` 核心（LIFO 释放 + 父子 `CancellationToken` 级联 + `DisposeFailures` 聚合），支持同时链接父级与外部 `CancellationToken`，补齐 `IAsyncDisposable`（为后续砍掉 `ShutdownStack` 铺路）。
  - 将 `LifetimeScopeBuilder` / `IScopeResolver` 拆为独立可选极简组合根，不与 VContainer 抢职责。

### 4. Pool（`ObjectPool.cs`）— 小改
- **对标**：`UnityEngine.Pool.ObjectPool<T>` / `Microsoft.Extensions.ObjectPool`
- **问题**：
  - `Dispose()` 调用 `ThrowIfDisposed()` 不幂等，违反 .NET `IDisposable` 规范。
  - `_create()` 返回 `null` 时静默返回 `null`；硬编码 `Log.For(_statsName).Error(...)` 且残留已砍的 `_statsName`。
  - 底层用 `Queue<T>`（FIFO），缺 `Prewarm(int count)` 与 `PooledObject<T>` RAII 结构。
- **决策**：
  - 修复 `Dispose()` 幂等与工厂 `null` fail-fast，移除 `_statsName` 及硬编码 `Log.For(...)`。
  - 底层改用 `Stack<T>`（LIFO），补齐 `Prewarm(int count)` 与 `readonly struct PooledObject<T>`。


## Round 3：Flow / Fsm / Buffers / Simulation / Threading（已确认）

### 1. Flow（`IFlow.cs`, `FlowMachine.cs`, `FlowMachineCore.cs`, `AsyncFlowBase.cs`）— 大改（重新定位）
- **对标**：GameFramework `Procedure` / UniTask 异步应用流程
- **问题**：
  - 与 `Fsm` 职责撞车（残留战斗状态机字段 `FlowFrames`），同时 `FlowMachineCore` 存在为不存在的层级 Flow 机预留的死抽象。
  - `AsyncFlowBase` 使用 `.ConfigureAwait(false)` 切到线程池后继续操作 `host.Request(...)`，存在主线程数据竞争；`Fail` 非 `virtual` 且硬编码 `Log.For("AsyncFlow").Fatal(...)`。
  - 实现已砍的 `IModuleStats`；`Request()` 返回 `bool` 却只抛异常或恒返回 `true`。
- **决策**：
  - 重新定界为**应用级粗粒度异步流程机**（Boot → Login → Lobby → Battle），原生支持 `OnEnterAsync` / `OnExitAsync` + `CancellationToken`。
  - 砍掉 `FlowMachineCore` 死抽象、`FlowFrames`、`IModuleStats` 与 `ConfigureAwait(false)` 线程坑，收敛为简洁单类 `FlowMachine<TId>`。

### 2. Fsm（`StateId.cs`, `IState.cs`, `IHState.cs`, `StateMachine.cs`, `HierarchicalStateMachine.cs`）— 留核心、小改
- **对标**：Unity HFSM / Unreal Gameplay StateTree
- **问题**：
  - `IState<TContext>` 与 `IHState<TContext>` 成员 100% 重复；接口散在根目录未归入 `Fsm/Contracts/`。
  - `BuildTree()` 缺少循环父节点检测与 `MaxDepth` 越界校验；未 `Start` 时调用 `Tick`/`CurrentStateId`/`CurrentLeafId` 直接 `NullReferenceException`。
  - 平面 `StateMachine` 未实现 `ISimulationTickable`（与 `HierarchicalStateMachine` 不一致）。
- **决策**：
  - 保留零 GC、LCA、`_version` 防重入与 `in TEvent` 冒泡核心；合并 `IState` / `IHState` 为单一 `IState<TContext>` 并移入 `Fsm/Contracts/`。
  - 补齐环检测、`MaxDepth` 校验与未启动 fail-fast；让 `StateMachine` 同步实现 `ISimulationTickable`。

### 3. Buffers（`RingBuffer.cs`）— 留（微调）
- **对标**：`CircularBuffer<T>` / Cysharp 零 GC 容器
- **问题**：
  - `TryFindBracket` 为弱网快照插值专用逻辑，耦合在通用容器内；`Clear()` 未满时清全数组；缺 `CopyTo(Span<T>)`。
- **决策**：
  - 保留 `RingBuffer<T>` 核心，清理旧里程碑注释；将 `TryFindBracket` 拆出为独立扩展方法（或移交未来网络层），补 `CopyTo(Span<T>)`。

### 4. Simulation（`FixedStepClock.cs`, `ISimulationTickable.cs`）— 留（微调并入 `Clock/`）
- **对标**：Glenn Fiedler Fix Your Timestep
- **问题**：
  - `Advance` 仅提供委托回调重载；目录仅 2 个小文件较零碎。
- **决策**：
  - 保留 `FixedStepClock` 与 `ISimulationTickable`，补无委托 `int Advance(float rawDeltaTime)` 或 `ISimulationTickable` 重载。
  - **目录合并**：将 `FixedStepClock` 与 `ISimulationTickable`（放入 `Clock/Contracts/`）并入 `Clock/`，移除独立 `Simulation/` 目录。

### 5. Threading（`MainThreadDispatcher.cs`）— 中改
- **对标**：`SynchronizationContext` / UniTask `PlayerLoop`
- **问题**：
  - 无锁 `ConcurrentQueue<Action>` 外层叠 `lock (_lifecycleGate)`，而 `Tick()` 却裸读非 `volatile` 的 `_disposed`。
  - `Dispose()` 不幂等；实现已砍的 `IModuleStats`；硬编码 `Log.For("MainThreadDispatcher").Error(...)`。
  - 缺 `IsMainThread` 与防闭包的带 state `Post` 重载；`IMainThreadDispatcher` 未移入 `Threading/Contracts/`。
- **决策**：
  - 去掉 `IModuleStats` 与硬编码日志（改为注入异常回调或 `ILogger`），`Dispose()` 改为幂等。
  - 移除多余 `lock`，改用 `Interlocked`/`volatile` 管生命周期；补 `IsMainThread` 与带 state 参数的 `Post` 重载，接口归入 `Threading/Contracts/`。


## Round 4：Boot / Command / Presentation / Recovery / Utils（已确认）

### 1. Boot（`BootPipeline.cs`, `ShutdownStack.cs`）— 留半砍半
- **问题**：
  - `BootPipeline.RunAsync` 使用 `.ConfigureAwait(false)`，在 Unity 中会把后续启动步骤切到线程池导致主线程违例；`IBootStep` 未放进 `Boot/Contracts/`。
  - `ShutdownStack` 与 `LifetimeScope`（补 `IAsyncDisposable` 后）完全重复，且存在 `.ConfigureAwait(false)` 与 `ForceDispose` 不幂等问题。
- **决策**：
  - **留（小改）** `BootPipeline`，移除 `.ConfigureAwait(false)`，将 `IBootStep` 移入 `Boot/Contracts/`。
  - **砍** `ShutdownStack`，由 `LifetimeScope` 的 `IAsyncDisposable` 统一承担 LIFO 同步/异步释放。

### 2. Command（`ICommand.cs`, `CommandBus.cs`）— 大改保留（泛型版）
- **对标**：MediatR / Cysharp VitalRouter
- **问题**：
  - 硬编码 `GmOnly` / `gmEnabled` / `CommandReject.GmBlocked` 及中文文案等业务权限逻辑。
  - 非泛型 `Send(ICommand)` / `SendAsync(ICommand)` 导致值类型命令装箱与闭包强转。
  - 硬编码 `Log.For("Command").Error(...)` 静默吞异常；契约未归入 `Command/Contracts/`。
- **决策**：
  - 保留并大改：移除所有 GM 业务字段与硬编码日志，改为零装箱泛型派发 `Send<TCommand>(in TCommand)` / `SendAsync<TCommand>(in TCommand, CancellationToken)`，将接口归入 `Command/Contracts/`。

### 3. Presentation（`PresentationHost.cs`）— 砍
- **问题**：硬编码 `PreSync/EntityMotion/WorldFx/Audio/Hud/Camera` 六阶段并绑定旧 EventBus 双 API，属于 `Test` 项目具体表现层。
- **决策**：整目录从 `com.liteframework.core` 移除。

### 4. Recovery（`RecoveryContract.cs`, `ErrorRecoveryService.cs`）— 砍
- **问题**：强绑定已砍的旧 `ErrorKind` 及清热更缓存/导出诊断/退游策略，接口命名不规范。
- **决策**：整目录从 `com.liteframework.core` 移除（未来若需通用退避重试，再在 `Utils/` 提供极简无耦合 `RetryPolicy`）。

### 5. Utils（`SafeCall.cs`）— 砍文件留目录
- **问题**：硬编码 `Log.For("SafeCall")` 全局静默吞异常，违背零依赖无状态定位。
- **决策**：删除 `SafeCall.cs`，保留 `Utils/` 目录存放真正无状态、零依赖的纯工具（如 `Guard`、`JsonText`）。


## Round 5：Asset / Vfs / Settings / 纯契约目录与命名空间统一（已确认）

### 1. Asset（`AssetContracts.cs`, `SharedLoadCoordinator.cs`）— 留核心、小改
- **对标**：Addressables / YooAsset 租约句柄
- **问题**：`LoadAsync` / `WaitAsync` 多处 `.ConfigureAwait(false)` 可能导致 `_unload` 在线程池执行触发 Unity 主线程异常；卸载失败硬编码 `Log.For(...)`。
- **决策**：保留 `AssetLease<T>`、`IAssetService` 与 `SharedLoadCoordinator<TKey, TAsset>` 核心；移除 `.ConfigureAwait(false)`，改为构造注入 `ILogger`/错误回调。

### 2. Vfs（`VirtualFileSystemContracts.cs`, `LocalVirtualFileSystem.cs`）— 留（小改）
- **问题**：`AvailableBytes` 直接 `new DriveInfo(...)` 在 WebGL/部分移动路径不安全；`RemoveTemporary` 硬编码 `Log.For(...)`。
- **决策**：保留 `SafeRelativePath`、`IVirtualFileSystem` 与 `LocalVirtualFileSystem`；移除硬编码日志，为 `AvailableBytes` 做跨平台安全降级。

### 3. Settings（`SettingContracts.cs`, `SettingService.cs`）— 中改
- **问题**：
  - `Setting<T>.Value` 每次读取都在锁内重新反序列化 JSON。
  - `Save()` 与 `SaveIfDirty()` 完全重复（内部无条件检查 `!_dirty`）。
  - `LoadCoreAsync` 经 `.ConfigureAwait(false)` 后在线程池触发 `Changed` 回调。
  - `Dispose()` 未释放 `_io`（`SemaphoreSlim`）；同步方法套了 `GetAwaiter().GetResult()` 伪异步包装；依赖旧 `Log.For`。
- **决策**：每个 `Setting<T>` 缓存强类型值（`Load` 时更新）；理清 `Save`/`SaveIfDirty`；移除 `Changed` 回调前的 `.ConfigureAwait(false)`；`Dispose` 释放 `_io`；清理旧日志。

### 4. 纯契约目录与全局命名空间统一
- **`Scene`（留、小改）**：移除无意义的 `UnloadSingleAsync`；将实例属性 `float Progress` 改为 `Load*Async(..., IProgress<float> progress = null, CancellationToken ct = default)`。
- **`Save` / `Serialization`（留、微调）**：保持精简契约。
- **`Config` / `Input`（暂砍）**：移除 1 行占位空壳接口，待接入真实配置表/输入插件时按实际需求定义。
- **全局命名空间统一**：彻底消除旧 5 包遗留的 `LiteFramework.Contracts.*`，`com.liteframework.core` 内所有契约与实现统一使用 **`LiteFramework.Core.<Domain>`**。

> **总基调（已锁定）**：严禁照搬 `Test` 旧代码；旧实现仅作微参考，所有模块的设计、契约与实现均以主流工业界标准为准。


## Round 6：`com.liteframework.unity`（已确认）

### 1. Host（`AppHostBase.cs`）— 中改
- **对标**：VContainer `LifetimeScope` + `PlayerLoop`
- **问题**：
  - `TickAll<TTickable>` 使用 `if (item is ITickable) ... else if (item is ILateTickable) ...` 链，导致同时实现多个 Tick 接口的服务在 `LateUpdate`/`FixedUpdate` 中误调 `Tick()`。
  - 仍绑定已砍的 `ShutdownStack`，且重复维护 `_services` 字典；公开暴露 `ResolveService<T>()` Service Locator 反模式；`ILateTickable`/`IFixedTickable` 散在 Unity 层而非 `Core/Clock/Contracts/`。
- **决策**：
  - 将 `TickAll` 拆为三个独立 `for` 循环，彻底消除派发错位 Bug。
  - 移除 `ShutdownStack`，改为托管根 `LifetimeScope`（`IAsyncDisposable`）；将 `ILateTickable` / `IFixedTickable` 移至 `Core/Clock/Contracts/`；去掉公开 `ResolveService`。

### 2. Asset（`ResourcesAssetService.cs`）— 小改
- **问题**：`ReleaseAsset` 每次释放 `GameObject`/`Component` 即调用 `Resources.UnloadUnusedAssets()` 引发全量 GC 卡顿；以 `string` 为键且按 `UnityEngine.Object` 加载会在同路径 `Texture2D`/`Sprite` 时取错类型。
- **决策**：移除释放时的 `Resources.UnloadUnusedAssets()`（改为显式方法或切场景处理）；协调器键改为 `(string Key, Type AssetType)`。

### 3. Scene（`UnitySceneService.cs`）— 中改
- **问题**：`WaitAsync` 用 `Task.Yield()` 逐帧轮询；残留已砍的 `UnloadSingleAsync`、非并发安全 `_progress` 与多余 `lock (_gate)`。
- **决策**：对齐新版 `ISceneService`（移除 `UnloadSingleAsync`，改用 `IProgress<float>` 参数）；无进度监听时纯用 `AsyncOperation.completed` + `TaskCompletionSource` 零轮询。

### 4. Pool（`GameObjectPool.cs`）— 小改
- **决策**：保留 `Stack<GameObject>` + `Prewarm` + `AssetLease<GameObject>` 骨架；补 `maxSize` 上限、可选 `onRent`/`onReturn` 回调、`Rent(Vector3 position, Quaternion rotation, Transform parent = null)`（先定位再 `SetActive(true)`），以及外部销毁 Unity 对象（`== null`）防护。

### 5. Logging / Vfs / Editor — 留（微调）
- `UnityLogSink`：改为实现新版 `ILogSink`（含异常走 `Debug.LogException`）。
- `UnityPathProvider`、`Editor/` 架构校验器 3 文件：保持核心逻辑，随命名空间统一微调 `using`。

---

## 最终目标目录结构与执行总清单

### `Packages/com.liteframework.core/Runtime/`（统一命名空间 `LiteFramework.Core.<Domain>`，`noEngineReferences: true`，`references: []`）
- `Asset/` (`Contracts/IAssetService.cs`, `AssetLease.cs`, `SharedLoadCoordinator.cs`)
- `Boot/` (`Contracts/IBootStep.cs`, `BootPipeline.cs`) — *已砍 `ShutdownStack`*
- `Buffers/` (`RingBuffer.cs`)
- `Clock/` (`Contracts/ITimeProvider.cs`, `Contracts/ITickable.cs` [含 `ITickable`/`ILateTickable`/`IFixedTickable`/`ISimulationTickable`], `SystemTimeProvider.cs`, `FakeTimeProvider.cs`, `GameClock.cs`, `FixedStepClock.cs`) — *已并入原 `Simulation/`，砍 `GameTimelineRunner`*
- `Command/` (`Contracts/ICommand.cs`, `CommandBus.cs`) — *去 GM 耦合，全泛型零装箱*
- `Errors/` (`ErrorCode.cs`, `ErrorKind.cs`, `LiteException.cs`) — *gRPC 风格技术分类*
- `Event/` (`Contracts/IEventBus.cs`, `EventBus.cs`) — *单一泛型 `Subscribe<T>`/`Publish<T>(in T)`*
- `Flow/` (`Contracts/IFlow.cs`, `FlowMachine.cs`) — *应用级异步流程机，砍 `FlowMachineCore`*
- `Fsm/` (`Contracts/IState.cs`, `StateId.cs`, `StateMachine.cs`, `HierarchicalStateMachine.cs`) — *合并 `IState`/`IHState`，补环检测与越界保护*
- `Logging/` (`Contracts/ILogger.cs`, `Contracts/ILogSink.cs`, `LoggerFactory.cs`, `RingBufferLogSink.cs`) — *6 级日志 + 多 Sink 管道，砍上帝接口 `ILog` 与 `Log.For` 分配*
- `Pool/` (`ObjectPool.cs`, `PooledObject.cs`) — *`Stack<T>` + `Prewarm` + RAII + 幂等 `Dispose`*
- `Save/` (`Contracts/ISaveStore.cs`)
- `Scene/` (`Contracts/ISceneService.cs`) — *无 `UnloadSingleAsync`，用 `IProgress<float>`*
- `Scope/` (`Contracts/IScopeResolver.cs`, `LifetimeScope.cs`, `LifetimeScopeBuilder.cs`) — *支持 `IAsyncDisposable` + 双令牌链接*
- `Serialization/` (`Contracts/ISerializer.cs`, `VfsSerializationExtensions.cs`)
- `Settings/` (`Contracts/ISettingService.cs`, `SettingService.cs`) — *值缓存 + 清理 `Save` 歧义 + 释放 `SemaphoreSlim`*
- `Threading/` (`Contracts/IMainThreadDispatcher.cs`, `MainThreadDispatcher.cs`) — *无多余锁 + 幂等 `Dispose` + `IsMainThread` + 防闭包 `Post`*
- `Utils/` (`Guard.cs`) — *已砍 `SafeCall.cs`*
- `Vfs/` (`Contracts/IVirtualFileSystem.cs`, `SafeRelativePath.cs`, `LocalVirtualFileSystem.cs`)
- **已整目录移除**：`Diagnostics/`（仅按需保留纯工具进 `Utils/`）、`Presentation/`、`Recovery/`、`Simulation/`（并入 `Clock/`）、`Config/`（暂砍空壳）、`Input/`（暂砍空壳）。

### 执行验收门禁
1. 严格按本评审文档执行，**不照搬 `Test` 旧实现**，全按主流 C#/.NET/Unity 工业界实现编写。
2. 同步更新 `Packages/com.liteframework.core/Tests/`、`Packages/com.liteframework.unity/Tests/` 与 `Assets/Samples/MinimalApp/`。
3. 运行 `PackageArchitectureValidator` 校验全绿。
4. 通过 Unity Pipeline（端口 `17801`，目标 `E:\unityProject\LiteFramework`）编译零 Error，EditMode + PlayMode 测试全绿。
