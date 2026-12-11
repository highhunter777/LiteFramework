# LiteFramework 输入系统与对象池/实体表现插件设计方案

## 1. 设计目标与包分层

本批落地两大核心运行时插件族，延续纯 C# 内核（`noEngineReferences: true`）与 Unity 适配分离架构：

1. **输入系统插件族**：
   - `com.liteframework.input.core`（**纯 C#，`noEngineReferences: true`**，仅依赖 `com.liteframework.core`）：负责具名零分配输入拦截器、栈式输入上下文切换、驱动抽象契约、路由器与改键持久化绑定。
   - `com.liteframework.input.inputsystem`（依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.liteframework.input.core`、`com.unity.inputsystem` `1.11.2`）：封装 Unity Input System 的 `InputActionAsset` 驱动与改键 JSON，并通过 `versionDefines` 条件编译提供 UI 返回键桥接。
2. **对象池与实体表现插件族**：
   - `com.liteframework.entity.core`（**纯 C#，`noEngineReferences: true`**，仅依赖 `com.liteframework.core`）：负责实体句柄（`Id` + `Generation`）、分组生命周期、异步生成取消保护与表现视图工厂契约。
   - `com.liteframework.entity.unity`（依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.liteframework.entity.core`）：提供独立可用的 `GameObjectPool`、`ComponentPool<T>`、`AssetPrefabPool`（对接 L0 `IAssetService` 托管 `AssetLease<GameObject>`）及唯一复用资产池的 `UnityEntityViewFactory`。

## 2. 详细设计

### 2.1 `com.liteframework.input.core`
- **程序集**：`LiteFramework.Input.Core`（`noEngineReferences: true`，仅引用 `LiteFramework.Core`）
- **命名空间**：`LiteFramework.Input.Core` / `LiteFramework.Input.Core.Contracts`
- **核心类型**：
  - `InputBlockerKey`：不可变结构体（`string Name`、`string Reason`）。
  - `InputBlocker`：
    - `RegisterCondition(InputBlockerKey key, Func<bool> isBlocking)`（重名或超容量显性抛异常，返回 `IDisposable` 注销令牌）。
    - `AcquireBlock(InputBlockerKey key)`（返回 `IDisposable` 令牌锁，释放即解除封锁，幂等释放）。
    - `bool Evaluate()`（热路径零分配，先登记者优先，同步更新 `IsBlocked` 与 `BlockedBy`）。
    - `bool IsBlocked`、`InputBlockerKey? BlockedBy`、`int Count`、`void Clear()`。
  - `InputContextStack`：
    - `string ActiveContext { get; }`、`int Depth { get; }`、`event Action<string> ActiveContextChanged`。
    - `IDisposable PushContext(string mapName)`（压栈激活目标上下文，释放令牌按任意顺序安全移除并恢复当前栈顶上下文）。
  - `IInputActionMapDriver`：`void SetActiveMap(string mapName)`、`void DisableAll()`、`string SaveBindingOverridesJson()`、`void LoadBindingOverridesJson(string json)`、`void ResetBindingOverrides()`。
  - `InputRouter`（`IDisposable`）：
    - 组合 `InputContextStack`、`InputBlocker` 与 `IInputActionMapDriver`。
    - `Refresh()`：对 `InputBlocker.Evaluate()` 求值；若被拦截调用 `driver.DisableAll()`，否则按 `ActiveContext` 切换活跃映射（状态未变化时不重复驱动）。
  - `InputRebindSettingsBinder`：桥接 L0 `ISettingService`（默认键 `"input.rebinds"`），提供 `LoadFromSettings()`、`SaveToSettings()` 与 `Reset()`。

### 2.2 `com.liteframework.input.inputsystem`
- **Unity 依赖**：在 `Packages/manifest.json` 添加 `"com.unity.inputsystem": "1.11.2"`。
- **主程序集**：`LiteFramework.Input.InputSystem`（引用 `LiteFramework.Core`、`LiteFramework.Unity`、`LiteFramework.Input.Core`、`Unity.InputSystem`）
  - `InputSystemActionMapDriver`：封装 `InputActionAsset`，按 `SetActiveMap(mapName)` 仅启用目标 `InputActionMap` 并禁用其余映射，`DisableAll()` 禁用全部映射，桥接 `SaveBindingOverridesAsJson()`、`LoadBindingOverridesFromJson()` 与 `RemoveAllBindingOverrides()`。
- **UI 返回桥接子程序集**：`LiteFramework.Input.UiBridge`（位于 `Runtime/UiBridge/`，通过 `versionDefines` 检测 `com.liteframework.ui.core` 定义 `LITEFRAMEWORK_UI_CORE` 并配置 `defineConstraints`，引用 `LiteFramework.Core`、`LiteFramework.Input.Core`、`LiteFramework.UI.Core`、`Unity.InputSystem`）
  - `InputSystemBackBridge`（`IDisposable`）：订阅指定 Cancel/Back `InputAction.performed`，在未被 `InputBlocker` 拦截时调用 `IUiNavigator.TryHandleBackAsync()`（捕获并记录异常，不向外抛未观察异常；`Dispose` 退订）。

### 2.3 `com.liteframework.entity.core`
- **程序集**：`LiteFramework.Entity.Core`（`noEngineReferences: true`，仅引用 `LiteFramework.Core`）
- **命名空间**：`LiteFramework.Entity.Core` / `LiteFramework.Entity.Core.Contracts`
- **核心类型**：
  - `EntityHandle`：不可变结构体（`int Id`、`int Generation`、`bool IsValid`），`Generation` 单调递增防复用误杀。
  - `EntityDescriptor`：不可变描述符（`string EntityKey`、`string Group = "Default"`、`int MaxIdle = 32`）。
  - `IEntityView`：`void OnBind(EntityHandle handle, object context)`、`void OnUnbind()`。
  - `IEntityViewFactory`：`ValueTask<IEntityView> AcquireAsync(EntityDescriptor descriptor, CancellationToken ct)`、`void Release(EntityDescriptor descriptor, IEntityView view)`、`void ClearPool(string group = null)`。
  - `IEntityService` / `EntityService`（`IDisposable`）：
    - `ValueTask<EntityHandle> SpawnAsync(EntityDescriptor descriptor, object context = null, CancellationToken ct = default)`（异步加载中途取消或服务已释放时自动调用 `factory.Release` 归还防泄漏）。
    - `bool Despawn(EntityHandle handle)`（校验 `Generation`，失效句柄静默返回 `false`）。
    - `int DespawnGroup(string group)`、`int DespawnAll()`、`int ActiveCount`、`bool TryGetView(EntityHandle handle, out IEntityView view)`、`bool TryGetView<TView>(EntityHandle handle, out TView view)`。

### 2.4 `com.liteframework.entity.unity`
- **程序集**：`LiteFramework.Entity.Unity`（引用 `LiteFramework.Core`、`LiteFramework.Unity`、`LiteFramework.Entity.Core`）
- **核心类型**：
  - `IPoolable`：`void OnSpawn()`、`void OnDespawn()`（采用非分配缓冲列表派发）。
  - `GameObjectPool`（`IDisposable`）：按 `prefab.GetInstanceID()` 分桶、非激活池根、`Prewarm`、`Spawn`（先设父级/位姿再激活）、`Release`（防外来物与重复归还、超 `maxIdle` 直接销毁）、Unity fake-null 防御、`Clear`、`Dispose`。
  - `ComponentPool<T>`（`IDisposable`）：单 Prefab 强类型组件池，零字典查找、零重复 `GetComponent`。
  - `AssetPrefabPool`（`IDisposable`）：对接 L0 `IAssetService`，按 `assetAddress` 异步 `PrewarmAsync` / `SpawnAsync` / `Release`，统一托管 `AssetLease<GameObject>`，内部复用 `GameObjectPool`，`Clear` / `Dispose` 归还全部租约。
  - `UnityEntityView`（`MonoBehaviour, IEntityView`）：通用实体表现基类，提供 `Handle`、`OnBind`、`OnUnbind` 虚方法。
  - `UnityEntityViewFactory`（`IEntityViewFactory, IDisposable`）：唯一复用 `AssetPrefabPool` 借还带 `UnityEntityView`（或任意实现了 `IEntityView` 的组件）的 Prefab，并在 `Release` 时自动交还池中。

## 3. `PackageArchitectureValidator` 边界规则

- `com.liteframework.input.core`、`com.liteframework.entity.core`：运行时必须 `noEngineReferences: true`，仅允许依赖 `com.liteframework.core`。
- `com.liteframework.input.inputsystem`：主运行时仅允许依赖 `core`、`unity`、`input.core` 与 `Unity.InputSystem`；`LiteFramework.Input.UiBridge` 仅允许依赖 `core`、`input.core`、`ui.core`、`Unity.InputSystem`。
- `com.liteframework.entity.unity`：仅允许依赖 `core`、`unity`、`entity.core` 与 Unity 内置模块。
- L0（`core`、`unity`）禁止反向依赖 `com.liteframework.input.*` 或 `com.liteframework.entity.*`。

## 4. 验收标准

- Unity 编译 0 错误；EditMode 与 PlayMode 全量测试通过；`Validate Packages` 0 错误 0 警告。
- 所有框架 `.cs` 文件严格遵守 `AGENTS.md` 中文 XML 文档注释规范。
