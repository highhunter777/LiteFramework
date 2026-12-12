# L1 输入系统、对象池与实体表现

输入 Core 管理动作映射的上下文、拦截和改键设置，Input System 适配程序集将这些规则应用到 `InputActionAsset`。实体 Core 管理句柄与分组生命周期，Unity 适配程序集借还预制体视图并管理资源租约。

## 包与程序集

| 包 | 包内目录与运行时程序集 | 直接包依赖 |
| --- | --- | --- |
| `com.liteframework.input` | `Runtime/Core/` → `LiteFramework.Input.Core`<br>`Runtime/InputSystem/` → `LiteFramework.Input.InputSystem`<br>`Runtime/UiBridge/` → `LiteFramework.Input.UiBridge`（条件编译） | `core`、`unity`、`com.unity.inputsystem@1.11.2` |
| `com.liteframework.entity` | `Runtime/Core/` → `LiteFramework.Entity.Core`<br>`Runtime/Unity/` → `LiteFramework.Entity.Unity`<br>`Runtime/Vfx/` → `LiteFramework.Vfx.Unity` | `core`、`unity` |

表中 LiteFramework 包依赖省略 `com.liteframework.` 前缀。输入和实体的 Core 程序集均设置 `noEngineReferences: true`。安装 `com.liteframework.ui` 时，`LiteFramework.Input.UiBridge` 的 asmdef 通过 `versionDefines` 定义 `LITEFRAMEWORK_UI_CORE` 并满足其编译约束。桥接程序集直接引用 `LiteFramework.Core`、`LiteFramework.Input.Core`、`LiteFramework.UI.Core` 和 `Unity.InputSystem`。同包的 VFX API 见 [Unity VFX](L1_BATCH3B_UTILITIES.md#unity-vfx)。

## 输入 Core

公开类型位于 `LiteFramework.Input.Core`，驱动契约位于 `LiteFramework.Input.Core.Contracts`。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `InputBlockerKey` | `InputBlockerKey(string name, string reason = null)`；`string Name { get; }`；`string Reason { get; }`；`bool Equals(InputBlockerKey other)`；`override bool Equals(object obj)`；`override int GetHashCode()`；`override string ToString()` | 只读结构体，实现 `IEquatable<InputBlockerKey>`。名称不能为空或空白，按区分大小写的序号规则比较。`Reason` 用于说明，默认为空字符串。 |
| `InputBlocker` | `InputBlocker(int capacity = 32)`；`bool IsBlocked { get; }`；`InputBlockerKey? BlockedBy { get; }`；`int Count { get; }` | 容量限制不同名称的条目数。`IsBlocked` 与 `BlockedBy` 反映最近一次求值结果。 |
| ↳ 条件与令牌 | `IDisposable RegisterCondition(InputBlockerKey key, Func<bool> isBlocking)`；`IDisposable AcquireBlock(InputBlockerKey key)` | 注册条件时名称必须未被占用。同名锁可以叠加，也可以加到已有条件的条目上。释放令牌撤销其对应的条件或一层锁。 |
| ↳ 求值与清空 | `bool Evaluate()`；`void Clear()` | 按注册顺序求值，遇到仍持有锁或条件返回 `true` 的首个条目即停止，更新 `BlockedBy`。`Clear()` 移除全部规则和锁并重置结果。 |
| `InputContextStack` | `string ActiveContext { get; }`；`int Depth { get; }`；`event Action<string> ActiveContextChanged`；`IDisposable PushContext(string mapName)` | 使用无参构造。最后压入且仍持有的上下文生效，空栈返回 `null`。令牌可乱序释放，活动名称变化时触发事件，栈变空时事件参数为 `null`。 |
| `IInputActionMapDriver` | `void SetActiveMap(string mapName)`；`void DisableAll()`；`string SaveBindingOverridesJson()`；`void LoadBindingOverridesJson(string json)`；`void ResetBindingOverrides()` | 定义动作映射切换和改键覆盖的读、写与重置。 |
| `InputRouter` | `InputRouter(InputContextStack contexts, InputBlocker blocker, IInputActionMapDriver driver)`；`void Refresh()`；`void Dispose()` | `Refresh()` 先求值拦截器，再取栈顶映射。拦截或空栈时禁用全部，其他情况应用栈顶映射。首次刷新会应用状态，之后仅在目标变化时调用驱动。释放时确保路由已禁用映射。 |
| `InputRebindSettingsBinder` | `const string DefaultKey = "input.rebinds"`；`InputRebindSettingsBinder(ISettingService settings, IInputActionMapDriver driver, string key = DefaultKey)`；`void LoadFromSettings()`；`void SaveToSettings()`；`void Reset()` | 启动时在设置服务加载完成后调用 `LoadFromSettings()`。空设置恢复默认绑定。改键后调用 `SaveToSettings()` 写入覆盖 JSON。`Reset()` 恢复默认绑定并清空设置。后两者同步调用 `ISettingService.SaveIfDirty()`。 |

让应用在上下文或锁变化后调用 `Refresh()`。条件委托读取每帧变化的状态时，也可由主循环逐帧刷新。路由器缓存已应用的目标，接入时由它统一管理同一输入资产的映射启停。

## Input System 适配

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `LiteFramework.Input.InputSystem.InputSystemActionMapDriver` | `InputSystemActionMapDriver(InputActionAsset asset)`；实现 `IInputActionMapDriver` 的全部方法 | `SetActiveMap` 禁用其他映射并启用目标映射。找不到目标时禁用全部并记录警告。改键使用 Input System 的绑定覆盖 JSON。空白 JSON 或因 `ArgumentException` 读取失败时恢复默认绑定，后者记录警告。 |
| `LiteFramework.Input.UiBridge.InputSystemBackBridge` | `InputSystemBackBridge(InputAction action, InputBlocker blocker, IUiNavigator navigator, ILogger logger = null)`；`void Dispose()` | 订阅 `action.performed`，每次触发重新求值拦截状态，放行时调用 `IUiNavigator.TryHandleBackAsync()`。处理异常时通过传入的 `ILogger` 或 `Debug.LogException` 记录。`Dispose()` 取消订阅。动作的启停由调用方或路由器负责。 |

## 指针锁定

Core 契约位于 `LiteFramework.Input.Core`。`PointerLockService` 通过租约栈覆盖默认模式，平台驱动位于 `LiteFramework.Input.InputSystem`。该驱动把模式映射到 Unity `Cursor.lockState` 和 `Cursor.visible`，`PointerLockFocusWatcher` 在应用重新获得焦点时重应用有效模式。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `PointerLockMode` | `Unlocked`、`Locked`、`Confined` | 定义解锁、锁定和窗口内限制三种模式。 |
| `IPointerLockDriver` | `void Apply(PointerLockMode mode)` | 执行平台模式切换。 |
| `IPointerLockService` | `PointerLockMode DefaultMode { get; }`；`PointerLockMode EffectiveMode { get; }`；`int ActiveUnlockCount { get; }`；`void SetDefaultMode(PointerLockMode mode)`；`IDisposable PushUnlockScope(string reason = null)`；`void Reapply()` | 描述默认模式、有效模式、活动解锁租约数及租约操作。 |
| `PointerLockService` | `PointerLockService(IPointerLockDriver driver, PointerLockMode defaultMode = PointerLockMode.Locked)`；实现 `IPointerLockService` 全部成员 | 每次解锁范围返回独立 `IDisposable`。范围可嵌套或乱序释放，只在最后一个范围释放后恢复默认模式。非法枚举值抛出 `ArgumentOutOfRangeException`。 |
| `UnityPointerLockDriver` | `void Apply(PointerLockMode mode)` | `Locked` 时锁定并隐藏光标，`Confined` 时限制光标且保持可见，`Unlocked` 时释放并显示。 |
| `PointerLockFocusWatcher` | `void Initialize(IPointerLockService service)` | `MonoBehaviour` 焦点观察器，获得焦点时调用服务的 `Reapply()`。 |
| `UiPointerLockBridge` | `UiPointerLockBridge(IPointerLockService pointerLock)`；`IDisposable AcquireModalScope(string reason = "UI modal")` | 由 `LiteFramework.Input.UiBridge` 提供，安装 `com.liteframework.ui` 时编译。界面模态期间持有租约，模态结束时释放。 |

指针锁定接入示例：

```csharp
using System;
using LiteFramework.Input.Core;
using LiteFramework.Input.InputSystem;

public sealed class PointerLockSession : IDisposable
{
    private readonly PointerLockService _pointerLock =
        new PointerLockService(new UnityPointerLockDriver(), PointerLockMode.Locked);
    private IDisposable _menuUnlock;

    public void OpenMenu() => _menuUnlock = _pointerLock.PushUnlockScope("菜单");

    public void CloseMenu()
    {
        _menuUnlock?.Dispose();
        _menuUnlock = null;
    }

    public IDisposable OpenModal(string reason) => _pointerLock.PushUnlockScope(reason);

    public void Dispose()
    {
        CloseMenu();
        _pointerLock.SetDefaultMode(PointerLockMode.Unlocked);
    }
}
```

若 UI Core 已安装，可改由 `UiPointerLockBridge.AcquireModalScope()` 获取模态租约，并在模态生命周期结束时释放。一个模态的关闭只释放它自己的令牌，不会覆盖其他仍然有效的解锁范围。

### 输入接入示例

运行时传入已加载的 `ISettingService`、UI 导航器以及含 `Gameplay/Jump` 和 `Menu/Back` 的 `InputActionAsset`。业务 asmdef 引用 `LiteFramework.Core`、`LiteFramework.Input.Core`、`LiteFramework.Input.InputSystem`、`LiteFramework.Input.UiBridge`、`LiteFramework.UI.Core` 和 `Unity.InputSystem`。创建会话后，每帧调用 `Tick()`。打开菜单时持有 `EnterMenu()` 返回的令牌，关闭时释放。临时禁止所有输入时持有 `BeginTransition()` 的令牌。`RebindJump` 接收 `Jump` 的绑定索引和控制路径，例如 `<Keyboard>/space`。

```csharp
using System;
using LiteFramework.Core.Settings;
using LiteFramework.Input.Core;
using LiteFramework.Input.InputSystem;
using LiteFramework.Input.UiBridge;
using LiteFramework.UI.Core.Contracts;
using UnityEngine.InputSystem;

/// <summary>在业务作用域内维护输入路由、改键设置和界面返回动作。</summary>
public sealed class InputSessionExample : IDisposable
{
    private readonly InputContextStack _contexts = new InputContextStack();
    private readonly InputBlocker _blocker = new InputBlocker();
    private readonly InputRouter _router;
    private readonly InputRebindSettingsBinder _rebinds;
    private readonly InputSystemBackBridge _backBridge;
    private readonly InputAction _jump;
    private readonly IDisposable _gameplay;
    private readonly IDisposable _loadingCondition;

    public InputSessionExample(InputActionAsset actions, ISettingService settings, IUiNavigator navigator)
    {
        var driver = new InputSystemActionMapDriver(actions);
        _jump = actions.FindAction("Gameplay/Jump", throwIfNotFound: true);
        InputAction back = actions.FindAction("Menu/Back", throwIfNotFound: true);
        _rebinds = new InputRebindSettingsBinder(settings, driver);
        _rebinds.LoadFromSettings();

        _router = new InputRouter(_contexts, _blocker, driver);
        _gameplay = _contexts.PushContext("Gameplay");
        _loadingCondition = _blocker.RegisterCondition(
            new InputBlockerKey("loading", "加载关卡"), () => IsLoading);
        _backBridge = new InputSystemBackBridge(back, _blocker, navigator);
    }

    public bool IsLoading { get; set; }

    public void Tick() => _router.Refresh();

    public IDisposable EnterMenu() => _contexts.PushContext("Menu");

    public IDisposable BeginTransition() =>
        _blocker.AcquireBlock(new InputBlockerKey("transition", "切换界面"));

    public void RebindJump(int bindingIndex, string controlPath)
    {
        _jump.ApplyBindingOverride(bindingIndex, controlPath);
        _rebinds.SaveToSettings();
    }

    public void ResetBindings() => _rebinds.Reset();

    public void Dispose()
    {
        _backBridge.Dispose();
        _loadingCondition.Dispose();
        _gameplay.Dispose();
        _router.Dispose();
    }
}
```

## 实体 Core

公开类型位于 `LiteFramework.Entity.Core`，接口位于 `LiteFramework.Entity.Core.Contracts`。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `EntityHandle` | `EntityHandle(int id, int generation)`；`int Id { get; }`；`int Generation { get; }`；`bool IsValid { get; }`；`bool Equals(EntityHandle other)`；`override bool Equals(object obj)`；`override int GetHashCode()`；`static bool operator ==(EntityHandle left, EntityHandle right)`；`static bool operator !=(EntityHandle left, EntityHandle right)` | 只读结构体，实现 `IEquatable<EntityHandle>`。编号和代次均须大于零。`default` 无效。服务用编号和代次识别一次生成，编号再利用后，旧代次的句柄无法命中新实体。`IsValid` 只检查数值，查询当前实体使用 `TryGetView`。 |
| `EntityDescriptor` | `const string DefaultGroup = "Default"`；`const int DefaultMaxIdle = 32`；`EntityDescriptor(AssetKey entityKey, string group = DefaultGroup, int maxIdle = DefaultMaxIdle)`；`AssetKey EntityKey { get; }`；`string Group { get; }`；`int MaxIdle { get; }` | 声明实体键、分组及归还时的空闲缓存上限。资源键须有效，组不能为空或空白，`maxIdle` 必须非负。`maxIdle: 0` 让归还的实例直接销毁。 |
| `IEntityView` | `void OnBind(EntityHandle handle, object context)`；`void OnUnbind()` | 接收业务上下文并绑定句柄，在回收时解除绑定。 |
| `IEntityViewFactory` | `ValueTask<IEntityView> AcquireAsync(EntityDescriptor descriptor, CancellationToken ct)`；`void Release(EntityDescriptor descriptor, IEntityView view)`；`void ClearPool(string group = null)` | 管理视图借还和空闲缓存。资源缺失时借用返回 `null`，`group: null` 清理所有组的空闲缓存。 |
| `IEntityService` | `int ActiveCount { get; }`；`ValueTask<EntityHandle> SpawnAsync(EntityDescriptor descriptor, object context = null, CancellationToken ct = default)`；`bool Despawn(EntityHandle handle)`；`int DespawnGroup(string group)`；`int DespawnAll()`；`bool TryGetView(EntityHandle handle, out IEntityView view)`；`bool TryGetView<TView>(EntityHandle handle, out TView view) where TView : class, IEntityView` | 继承 `IDisposable`。生成成功后可按句柄查询活动视图。单个回收返回是否命中，批量回收返回被移除的实体数。 |
| `EntityService` | `EntityService(IEntityViewFactory factory)`；实现 `IEntityService` 的全部成员 | 借到视图后先执行 `OnBind`，再发布活动句柄。工厂返回 `null` 时生成返回 `default`。发布前取消或绑定失败时，服务负责归还已借到的视图。回收时先注销句柄，再调用 `OnUnbind` 并归还视图。 |

`DespawnGroup` 和 `DespawnAll` 回收当前已发布的实体。卸载分组时，先取消或等待该组尚未结束的生成，再调用 `DespawnGroup(group)` 与工厂的 `ClearPool(group)`。`EntityService.Dispose()` 回收活动实体，待进行中的操作收尾后清理工厂空闲池。工厂由应用持有，确保服务与生成调用都已结束后再释放工厂。

## Unity VFX

`LiteFramework.Vfx.Unity` 提供受 `IAssetService` 管理的粒子特效服务。播放请求可带 `Owner`，再用 `StopAll(owner, immediate)` 按归属停止。注入 `GameClock` 后，特效时限跟随 `TotalSeconds`，暂停时冻结。

| 类型 | 公开 API | 行为 |
| --- | --- | --- |
| `VfxOverflowPolicy` | `Reject`；`RecycleOldest` | 活动预算已满时拒绝播放或回收最早开始的特效。 |
| `VfxServiceOptions` | `int MaxActive { get; set; } = 0`；`VfxOverflowPolicy OverflowPolicy { get; set; } = RecycleOldest`；`GameClock Clock { get; set; }` | 零上限表示不限。未注入时使用 `Time.unscaledTime`。 |
| `VfxPlayRequest` | 原构造参数后新增 `object owner = null`；`object Owner { get; }` | 保留已有构造用法，按对象归属批量回收。 |
| `IVfxService` | `void StopAll(object owner, bool immediate = false)` | 按归属停止活动特效。 |
| `UnityVfxService` | 旧构造函数仍可用；`UnityVfxService(IAssetService assets, Transform poolParent, VfxServiceOptions options)`；`RejectedCount`；`AutoRecycledCount` | 统计预算拒绝数与自动淘汰数。 |

## Unity 对象池与视图

下列类型位于 `LiteFramework.Entity.Unity`。借还、清池及使用这些工厂的实体操作在 Unity 主线程发起。各池将空闲实例放在禁用的池根节点下。位置和旋转重载以世界坐标为准，简写重载采用 `Vector3.zero` 和 `Quaternion.identity`。预热将空闲数量补到 `count` 与 `maxIdle` 中的较小值。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `IPoolable` | `void OnSpawn()`；`void OnDespawn()` | 池通知根对象和子对象上实现接口的 `MonoBehaviour`，包括未启用的子对象。`OnSpawn` 在激活后调用，`OnDespawn` 在停用前调用。可在此恢复或清除实例状态。 |
| `GameObjectPool` | `GameObjectPool(Transform parent = null)`；`void Prewarm(GameObject prefab, int count, int maxIdle = EntityDescriptor.DefaultMaxIdle)`；`GameObject Spawn(GameObject prefab, Transform parent = null)`；`GameObject Spawn(GameObject prefab, Vector3 position, Quaternion rotation, Transform parent = null)`；`bool Release(GameObject instance, int maxIdle = EntityDescriptor.DefaultMaxIdle)`；`void Clear()`；`void Dispose()` | 按预制体缓存 `GameObject`，`Release` 将实例归还到借出它的池。重复归还或传入非本池的实例返回 `false`。 |
| `ComponentPool<T>` | `ComponentPool(T prefab, int maxIdle = EntityDescriptor.DefaultMaxIdle, Transform parent = null)`；`void Prewarm(int count)`；`T Spawn(Transform parent = null)`；`T Spawn(Vector3 position, Quaternion rotation, Transform parent = null)`；`bool Release(T instance)`；`void Clear()`；`void Dispose()` | `where T : Component`。构造时绑定一个预制体组件，借还时返回和接收该类型，池管理组件所在的对象。 |
| `AssetPrefabPool` | `AssetPrefabPool(IAssetService assets, Transform parent = null)`；`ValueTask PrewarmAsync(AssetKey assetKey, int count, int maxIdle = EntityDescriptor.DefaultMaxIdle, CancellationToken ct = default)`；`ValueTask<GameObject> SpawnAsync(AssetKey assetKey, Transform parent = null, CancellationToken ct = default)`；`ValueTask<GameObject> SpawnAsync(AssetKey assetKey, Vector3 position, Quaternion rotation, Transform parent = null, CancellationToken ct = default)`；`bool Release(AssetKey assetKey, GameObject instance, int maxIdle = EntityDescriptor.DefaultMaxIdle)`；`void Clear()`；`void Dispose()` | 通过 `IAssetService` 按地址加载预制体。公开借还方法使用默认组，实例须以借出时的地址归还。资源缺失时记录警告，`SpawnAsync` 返回 `null`。有缓存条目时池持有预制体租约。 |
| `UnityEntityView` | `EntityHandle Handle { get; }`；`virtual void OnBind(EntityHandle handle, object context)`；`virtual void OnUnbind()` | `MonoBehaviour` 基类，实现 `IEntityView`。默认绑定时保存句柄，解绑时置为 `default`。派生类重写时可调用基类以保留这两个行为。 |
| `UnityEntityViewFactory` | `UnityEntityViewFactory(IAssetService assets, Transform spawnParent = null, Transform poolParent = null)`；`ValueTask<IEntityView> AcquireAsync(EntityDescriptor descriptor, CancellationToken ct)`；`void Release(EntityDescriptor descriptor, IEntityView view)`；`void ClearPool(string group = null)`；`void Dispose()` | 实现 `IEntityViewFactory` 和 `IDisposable`。用 `EntityKey` 作为预制体地址，按地址和组借还实例，归还时使用 `MaxIdle`。预制体根对象须有实现 `IEntityView` 的组件，否则记录警告、丢弃该实例并返回 `null`。 |

`GameObjectPool`、`ComponentPool<T>` 和 `AssetPrefabPool` 的 `Clear()` 清理借出和空闲实例，池可继续使用。`Dispose()` 关闭池。`AssetPrefabPool` 清池时也释放对应资源租约。实体工厂为不同组分别缓存实例，同一地址的分组共享底层资源租约。工厂的 `ClearPool(group)` 清理该组空闲视图，有借出视图的条目会在最后一个实例归还时释放，期间再次借用会恢复该条目的缓存。

在实体流程中，池先激活对象并通知 `IPoolable.OnSpawn`，随后服务调用 `IEntityView.OnBind`。回收时服务先调用 `IEntityView.OnUnbind`，池随后通知 `IPoolable.OnDespawn` 并停用对象。

## Unity VFX

`LiteFramework.Vfx.Unity` 提供受 `IAssetService` 管理的粒子特效服务。`VfxServiceOptions.MaxActive` 可设定活动数量，`OverflowPolicy` 选择拒绝新播放或回收最早播放的特效。播放请求可带 `Owner`，再用 `StopAll(owner, immediate)` 按归属停止。注入 `GameClock` 后，时长到期跟随游戏时钟，暂停时冻结。详见 [Unity VFX API](L1_BATCH3B_UTILITIES.md#unity-vfx)。

### 对象池与实体接入示例

从 Unity 主线程调用以下方法。`prefab` 可直接用于预热和借还。实体部分传入已初始化的 `IAssetService` 与一个可加载的预制体地址，预制体根对象挂 `UnityEntityView` 或其派生组件。示例生成两个分组的实体，验证同组归还后复用原视图、旧句柄失效，并清理遭遇组而保留常驻组。业务 asmdef 引用 `LiteFramework.Core`、`LiteFramework.Entity.Core` 和 `LiteFramework.Entity.Unity`。

```csharp
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Entity.Core;
using LiteFramework.Entity.Unity;
using UnityEngine;

/// <summary>演示预制体对象池以及实体的生成、复用和分组回收。</summary>
public static class EntityPoolingExample
{
    public static void UsePrefabPool(GameObject prefab, Transform spawnRoot, Transform poolRoot)
    {
        using var pool = new GameObjectPool(poolRoot);
        pool.Prewarm(prefab, count: 1, maxIdle: 1);
        GameObject first = pool.Spawn(prefab, spawnRoot);
        pool.Release(first, maxIdle: 1);
        GameObject reused = pool.Spawn(prefab, spawnRoot);
        Debug.Assert(reused == first);
        pool.Release(reused, maxIdle: 1);
    }

    public static async Task UseEntitiesAsync(IAssetService assets, AssetKey prefabKey,
        Transform spawnRoot, Transform poolRoot, CancellationToken ct = default)
    {
        using var factory = new UnityEntityViewFactory(assets, spawnRoot, poolRoot);
        using var entities = new EntityService(factory);

        var encounter = new EntityDescriptor(prefabKey, group: "Encounter", maxIdle: 1);
        var persistent = new EntityDescriptor(prefabKey, group: "Persistent", maxIdle: 1);
        EntityHandle first = await entities.SpawnAsync(encounter, context: "第一波", ct: ct);
        if (!entities.TryGetView(first, out UnityEntityView firstView)) return;

        EntityHandle resident = await entities.SpawnAsync(persistent, context: "常驻", ct: ct);
        if (!resident.IsValid) return;

        entities.Despawn(first);
        EntityHandle reused = await entities.SpawnAsync(encounter, context: "第二波", ct: ct);
        if (!entities.TryGetView(reused, out UnityEntityView reusedView)) return;
        Debug.Assert(firstView == reusedView);
        Debug.Assert(first != reused && !entities.TryGetView(first, out _));

        int despawned = entities.DespawnGroup(encounter.Group);
        factory.ClearPool(encounter.Group);
        Debug.Assert(despawned == 1 && entities.TryGetView(resident, out _));
    }
}
```
