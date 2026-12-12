# L1 配置快照、异步、序列化、特效与指针锁定

本文补充 Batch 3B 验收的 L1 能力。配置、序列化与异步桥接包分别提供可组合的运行时服务，VFX 和指针锁定包连接 Unity 平台行为。业务组合根负责创建服务、注入资源或驱动，并按其生命周期释放服务。

## 包与程序集

| 包 | 包内目录与运行时程序集 | 直接包依赖 | 说明 |
| --- | --- | --- | --- |
| `com.liteframework.config` | `Runtime/Core/` → `LiteFramework.Config.Core`<br>`Runtime/Luban/` → `LiteFramework.Config.Luban` | `core`、`unity`、`com.code-philosophy.luban@1.2.0` | 通用配置快照、加载与校验，Luban 字节表容器及快照发布。 |
| `com.liteframework.async.unitask` | `Runtime/` → `LiteFramework.Async.UniTask`<br>`Runtime/UiBridge/` → `LiteFramework.Async.UniTask.UiBridge`（条件） | `core`、`com.cysharp.unitask@2.5.11` | 标准异步类型与 UniTask 转换、Unity 帧等待及可选 UI 导航扩展。 |
| `com.liteframework.serialization.newtonsoft` | `Runtime/` → `LiteFramework.Serialization.Newtonsoft` | `core`、`com.unity.nuget.newtonsoft-json@3.2.1` | 文本和二进制 JSON 序列化、本地原子存档。 |
| `com.liteframework.entity` | `Runtime/Core/` → `LiteFramework.Entity.Core`<br>`Runtime/Unity/` → `LiteFramework.Entity.Unity`<br>`Runtime/Vfx/` → `LiteFramework.Vfx.Unity` | `core`、`unity` | VFX 使用同包的实体预制体池播放粒子特效并回收实例。 |
| `com.liteframework.input` | `Runtime/Core/` → `LiteFramework.Input.Core`<br>`Runtime/InputSystem/` → `LiteFramework.Input.InputSystem`<br>`Runtime/UiBridge/` → `LiteFramework.Input.UiBridge`（条件） | `core`、`unity`、`com.unity.inputsystem@1.11.2` | 指针模式、解锁租约、Unity 光标驱动和 UI 模态桥接。 |

表中 LiteFramework 包依赖省略 `com.liteframework.` 前缀。安装 `com.liteframework.ui` 时，UniTask 与 Input 的 UI 桥接 asmdef 定义 `LITEFRAMEWORK_UI_CORE` 并参与编译。两者均引用 `LiteFramework.UI.Core`，其中 UniTask 桥接设置 `noEngineReferences: true`。

## 配置快照与 Luban

### 通用配置 Core

公开类型位于 `LiteFramework.Config.Core`。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `ConfigSnapshot<TConfig>` | `ConfigSnapshot(TConfig value, string digestHex, long version, DateTime loadedAtUtc)`；`TConfig Value { get; }`；`string DigestHex { get; }`；`long Version { get; }`；`DateTime LoadedAtUtc { get; }` | 表示一次已发布配置、其摘要、递增版本和 UTC 加载时间。空摘要规范为 `string.Empty`。 |
| `ConfigLoadResult<TConfig>` | `ConfigLoadResult(TConfig value, string digestHex)`；`TConfig Value { get; }`；`string DigestHex { get; }` | 配置源返回的候选配置和摘要。 |
| `IConfigSource<TConfig>` | `ValueTask<ConfigLoadResult<TConfig>> LoadAsync(CancellationToken ct = default)` | 提供可取消的候选配置加载。 |
| `IConfigSnapshotService<TConfig>` | `bool IsLoaded { get; }`；`TConfig Current { get; }`；`ConfigSnapshot<TConfig> CurrentSnapshot { get; }`；`string DigestHex { get; }`；`event Action<ConfigSnapshot<TConfig>> Reloaded`；`ValueTask<TConfig> LoadAsync(CancellationToken ct = default)`；`ValueTask<TConfig> ReloadAsync(CancellationToken ct = default)`；`void Dispose()` | 继承 `IDisposable`。初次加载后可读取当前值或快照，重载成功后发布新快照。未加载时读取 `Current` 抛出 `InvalidOperationException`，释放后操作抛出 `ObjectDisposedException`。 |
| `ConfigReloadedEvent<TConfig>` | `ConfigReloadedEvent(ConfigSnapshot<TConfig> snapshot)`；`ConfigSnapshot<TConfig> Snapshot { get; }` | 只读事件结构，可由 Core 事件总线订阅。 |
| `ConfigSnapshotService<TConfig>` | `ConfigSnapshotService(IConfigSource<TConfig> source, Func<TConfig, string> validator = null, IEventBus eventBus = null)`；实现 `IConfigSnapshotService<TConfig>` 全部成员 | 串行执行加载，验证通过且未取消后原子替换快照。验证函数返回非空错误文本时加载失败。首次 `LoadAsync` 后续调用返回现有值，`ReloadAsync` 总是重新读取。成功切换时先触发 `Reloaded`，再向可选事件总线发布 `ConfigReloadedEvent<TConfig>`。 |

事件处理器运行在加载调用的异步上下文。验证或源加载失败时旧快照保持有效。调用方应在所属作用域结束时释放服务。

### Luban 适配

类型位于 `LiteFramework.Config.Luban`。`LubanConfigContainer<TTables>` 实现 `IConfigSnapshotService<TTables>`，将声明的表名按序读取字节、计算 SHA-256 摘要、调用表工厂并通过可选校验后发布一组一致的表对象。`CurrentSnapshot` 的版本从 1 递增，包含摘要和 UTC 时间。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `ILubanByteLoader` | `ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct)` | 返回由调用方持有的表字节。 |
| `LubanConfigOptions` | `IReadOnlyList<string> TableNames { get; set; }`；`bool LoadConcurrently { get; set; }`（默认 `true`） | 表名须唯一且为单个安全相对文件名。 |
| `FileLubanByteLoader` | `FileLubanByteLoader(string directory)`；`ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct)` | 从目录读取 `<tableName>.bytes`。 |
| `AssetLubanByteLoader` | `AssetLubanByteLoader(IAssetService assets, string addressTemplate = "Config/{0}")`；`ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct)` | 将资源地址模板的格式化结果构造为 `AssetKey`，加载 `TextAsset`，复制字节后释放资源租约。 |
| `LubanConfigContainer<TTables>` | `LubanConfigContainer(ILubanByteLoader loader, LubanConfigOptions options, Func<Func<string, ByteBuf>, TTables> factory, Func<TTables, string> validator = null)`；`bool IsLoaded { get; }`；`TTables Current { get; }`；`ConfigSnapshot<TTables> CurrentSnapshot { get; }`；`string DigestHex { get; }`；`event Action<TTables> Reloaded`；显式实现 `IConfigSnapshotService<TTables>.Reloaded`；`ValueTask<TTables> LoadAsync(CancellationToken ct = default)`；`ValueTask<TTables> ReloadAsync(CancellationToken ct = default)`；`void Dispose()` | 工厂仅能请求 `TableNames` 声明的表。无效配置以 `config.luban.validation-failed` 错误码失败。容器对外另提供 `Action<TTables>` 的公开重载事件，接口快照事件为显式实现。 |

Luban 工厂通常由代码生成的表类型构造，例如 `new Tables(loader)`。容器负责表字节的读取和发布，不拥有传入的资源服务或字节加载器。

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Config.Core;
using LiteFramework.Config.Luban;
using Luban;

public sealed class ConfigTablesExample : IDisposable
{
    private readonly LubanConfigContainer<ExampleTables> _tables;

    public ConfigTablesExample(ILubanByteLoader loader)
    {
        _tables = new LubanConfigContainer<ExampleTables>(loader,
            new LubanConfigOptions { TableNames = new[] { "tables" } },
            _ => new ExampleTables(),
            tables => tables.IsValid ? null : "配置校验失败");
    }

    public async ValueTask<ExampleTables> LoadAsync(CancellationToken ct = default)
    {
        IConfigSnapshotService<ExampleTables> snapshots = _tables;
        ExampleTables current = await snapshots.LoadAsync(ct);
        ConfigSnapshot<ExampleTables> snapshot = snapshots.CurrentSnapshot;
        Console.WriteLine($"配置版本 {snapshot.Version}，摘要 {snapshot.DigestHex}");
        return current;
    }

    public ValueTask<ExampleTables> ReloadAsync(CancellationToken ct = default) =>
        _tables.ReloadAsync(ct);

    public void Dispose() => _tables.Dispose();
}

public sealed class ExampleTables
{
    public bool IsValid => true;
}
```

此处 `ExampleTables` 用于展示类型形状，项目接入时应替换为 Luban 生成的表集合，并在工厂中用 `ByteBuf` 构造它。

## UniTask 与 Unity 帧等待

基础程序集位于 `LiteFramework.Async.UniTask`，类型位于同名命名空间。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `UniTaskBridgeExtensions` | `UniTask AsUniTask(this Task task)`；`UniTask<T> AsUniTask<T>(this Task<T> task)`；`UniTask AsUniTask(this ValueTask task)`；`UniTask<T> AsUniTask<T>(this ValueTask<T> task)`；`Task AsTask(this UniTask task)`；`Task<T> AsTask<T>(this UniTask<T> task)`；`CancellationTokenSource LinkToDestroy(this GameObject gameObject, CancellationToken token = default)` | 转换 Task/ValueTask 与 UniTask。`LinkToDestroy` 将调用方令牌和对象销毁令牌关联，返回的 CTS 由调用方释放。 |
| `IUnityFrameWaiter` | `UniTask NextFrameAsync(PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default)`；`UniTask DelayFramesAsync(int frames, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default)`；`UniTask DelayAsync(float seconds, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default)`；`UniTask WaitUntilAsync(Func<bool> predicate, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default)` | 以 PlayerLoop 时机为单位等待，并接受取消令牌。 |
| `UnityFrameWaiter` | 实现 `IUnityFrameWaiter` | 负帧数、负时长和空条件委托分别抛出 `ArgumentOutOfRangeException`、`ArgumentOutOfRangeException` 和 `ArgumentNullException`。时间延迟遵循 Unity 时间缩放。 |
| `AssetServiceUniTaskExtensions` | `UniTask<AssetLease<T>> LoadUniTaskAsync<T>(this IAssetService assets, AssetKey key, CancellationToken ct = default) where T : class`；`UniTask<(bool Found, AssetLease<T> Lease)> TryLoadUniTaskAsync<T>(this IAssetService assets, AssetKey key, CancellationToken ct = default) where T : class` | 将资源服务的 ValueTask 包装为 UniTask。成功取得的 `AssetLease<T>` 仍须由调用方释放。 |

安装 `com.liteframework.ui` 后可引用条件程序集 `LiteFramework.Async.UniTask.UiBridge`。其 `UiNavigatorUniTaskExtensions` 提供 `OpenUniTaskAsync(this IUiNavigator navigator, string key, object args = null, CancellationToken ct = default)`、`CloseUniTaskAsync(this IUiNavigator navigator, UiWindowHandle handle, CancellationToken ct = default)` 和 `CloseAllUniTaskAsync(this IUiNavigator navigator, CancellationToken ct = default)`，返回对应的 `UniTask<UiWindowHandle>`、`UniTask<bool>` 与 `UniTask<int>`。

```csharp
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using LiteFramework.Async.UniTask;
using LiteFramework.Core.Asset;
using UnityEngine;

public sealed class AsyncAssetExample : MonoBehaviour
{
    public async UniTask<GameObject> LoadNextFrameAsync(IAssetService assets, AssetKey key)
    {
        using CancellationTokenSource lifetime = this.gameObject.LinkToDestroy();
        var waiter = new UnityFrameWaiter();
        await waiter.NextFrameAsync(ct: lifetime.Token);
        using AssetLease<GameObject> lease = await assets.LoadUniTaskAsync<GameObject>(key, lifetime.Token);
        return lease.Asset;
    }
}
```

此示例返回的 Unity 对象会在租约释放后失去资源服务提供的持有保障。若对象需要继续使用，应按资源服务契约维持租约，或在适当生命周期内实例化对象。

## Newtonsoft 序列化与原子存档

类型位于 `LiteFramework.Serialization.Newtonsoft`。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `NewtonsoftSerializerOptions` | `bool Indented { get; set; }`；`bool IgnoreCircularReferences { get; set; }`（默认 `true`）；`IReadOnlyCollection<Type> AllowedTypes { get; set; }`；`bool IncludeUnityConverters { get; set; }`（默认 `true`） | 控制格式、循环引用处理、多态类型白名单和 Unity 结构体转换器。 |
| `NewtonsoftJsonSerializer` | `NewtonsoftJsonSerializer(NewtonsoftSerializerOptions options = null)`；`string Serialize<T>(T value)`；`T Deserialize<T>(string text)`；显式实现 `IBinarySerializer.Serialize<T>(T value)` 与 `IBinarySerializer.Deserialize<T>(byte[] bytes)` | 同时实现 `ITextSerializer`、`IBinarySerializer`。配置多态白名单时，只有名单中的类型可以写入或读回类型信息。 |
| `UnityNewtonsoftConverters` | `static void AddTo(JsonSerializerSettings settings)` | 为 `Vector2/3/4`、`Quaternion`、`Color`、`Color32`、`Rect` 和 `Bounds` 注册数值转换器。 |
| `SaveEnvelope<T>` | `int SchemaVersion { get; set; }`；`T Data { get; set; }` | 存档 JSON 的版本信封。 |
| `AtomicFileSaveStore` | `AtomicFileSaveStore(string directory = null)`；`ValueTask<byte[]> ReadAsync(string key, CancellationToken ct = default)`；`Task WriteAtomicAsync(string key, byte[] data, CancellationToken ct = default)`；`Task DeleteAsync(string key, CancellationToken ct = default)` | 实现 `ISaveStore`。默认目录为 `Application.persistentDataPath/Saves`，文件使用 `.sav`、临时 `.tmp` 和备份 `.bak`。键只允许字母、数字、下划线和连字符。写入先落临时文件并校验，再替换主文件。 |
| `JsonSaveService` | `JsonSaveService(ISaveStore store, ITextSerializer serializer)`；`Task SaveAsync<T>(string key, T value, int schemaVersion, CancellationToken ct = default)`；`ValueTask<T> LoadAsync<T>(string key, int schemaVersion, Func<int, T, T> migrate = null, CancellationToken ct = default)` | 保存版本信封。版本不同则通过迁移委托传入旧版本号和旧数据并返回新数据。若主档读取或解码失败且存储为 `AtomicFileSaveStore`，会尝试读取备份。 |

迁移函数需要覆盖当前项目可能读取到的旧版本。无迁移委托时遇到版本不匹配会抛出 `InvalidDataException`。

```csharp
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Serialization.Newtonsoft;

public sealed class PlayerSaveV2
{
    public int Level { get; set; }
    public int Coins { get; set; }
}

public static class JsonSaveExample
{
    public static async Task<PlayerSaveV2> SaveAndLoadAsync(CancellationToken ct = default)
    {
        var serializer = new NewtonsoftJsonSerializer(
            new NewtonsoftSerializerOptions { Indented = true });
        var store = new AtomicFileSaveStore();
        var saves = new JsonSaveService(store, serializer);

        await saves.SaveAsync("player", new PlayerSaveV2 { Level = 3, Coins = 50 }, 2, ct);
        return await saves.LoadAsync<PlayerSaveV2>("player", 2, Migrate, ct);
    }

    private static PlayerSaveV2 Migrate(int oldVersion, PlayerSaveV2 data)
    {
        if (oldVersion == 1) data.Coins = 0;
        return data;
    }
}
```

## Unity VFX

类型位于 `LiteFramework.Vfx.Unity`。服务在 Unity 主线程调用，使用 `AssetPrefabPool` 按地址加载和复用特效预制体。实例上的全部 `ParticleSystem` 会启动，`VfxAutoRecycleAgent` 会跟随挂点、检查粒子存活和可选非缩放时限，并在结束时归还实例。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `VfxHandle` | `VfxHandle(long id, int generation)`；`long Id { get; }`；`int Generation { get; }`；`bool Equals(VfxHandle other)`；重写 `Equals(object)` 与 `GetHashCode()` | 只读、可相等比较的活动播放标识。停止或查询会同时校验编号和代次。 |
| `VfxPlayRequest` | `VfxPlayRequest(AssetKey assetKey, Vector3 position, Quaternion rotation, Transform followTarget = null, bool followRotation = true, Vector3? scale = null, float durationOverride = 0)`；只读属性 `AssetKey`、`Position`、`Rotation`、`FollowTarget`、`FollowRotation`、`Scale`、`DurationOverride` | 声明预制体地址、初始位姿、可选挂点、旋转跟随、缩放和自动回收时限。缺省缩放为 `Vector3.one`。 |
| `IVfxService` | `ValueTask<VfxHandle> PlayAsync(VfxPlayRequest request, CancellationToken ct = default)`；`bool Stop(VfxHandle handle, bool immediate = false)`；`void StopAll(bool immediate = false)`；`bool IsAlive(VfxHandle handle)`；`int ActiveCount { get; }`；`void Dispose()` | 继承 `IDisposable`。非立即停止会停止发射并等待粒子结束，立即停止清理粒子并回收。 |
| `UnityVfxService` | `UnityVfxService(IAssetService assets, Transform poolParent = null)`；实现 `IVfxService` 全部成员 | `PlayAsync` 在资源缺失时返回 `default` 句柄。无效空白地址抛出 `ArgumentException`。释放服务会立即停止活动特效并释放内部池。 |
| `VfxAutoRecycleAgent` | `MonoBehaviour` | 由服务内部添加和配置。监测粒子系统及可选时限，勿由业务代码直接初始化。 |

```csharp
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Vfx.Unity;
using UnityEngine;

public static class VfxExample
{
    public static async Task PlayImpactAsync(IAssetService assets, Transform target,
        CancellationToken ct = default)
    {
        using var vfx = new UnityVfxService(assets);
        var request = new VfxPlayRequest(new AssetKey("Vfx/Impact"), target.position,
            target.rotation, followTarget: target, durationOverride: 4f);
        VfxHandle handle = await vfx.PlayAsync(request, ct);
        if (vfx.IsAlive(handle))
            vfx.Stop(handle, immediate: false);
    }
}
```

示例中的服务作用域结束时会立即回收仍活动的实例。若特效需跨越当前方法继续播放，应由更长生命周期持有 `IVfxService`。

## 指针锁定

Core 类型位于 `LiteFramework.Input.Core`，Unity 驱动位于 `LiteFramework.Input.InputSystem`，UI 桥接位于条件程序集 `LiteFramework.Input.UiBridge`。

| 类型 | 公开签名 | 行为 |
| --- | --- | --- |
| `PointerLockMode` | `Unlocked`、`Locked`、`Confined` | Unity 光标的解锁、锁定和窗口内限制模式。 |
| `IPointerLockDriver` | `void Apply(PointerLockMode mode)` | 抽象平台模式应用。 |
| `IPointerLockService` | `PointerLockMode DefaultMode { get; }`；`PointerLockMode EffectiveMode { get; }`；`int ActiveUnlockCount { get; }`；`void SetDefaultMode(PointerLockMode mode)`；`IDisposable PushUnlockScope(string reason = null)`；`void Reapply()` | 临时租约存在时有效模式为 `Unlocked`，否则为默认模式。 |
| `PointerLockService` | `PointerLockService(IPointerLockDriver driver, PointerLockMode defaultMode = PointerLockMode.Locked)`；实现 `IPointerLockService` 全部成员 | 每次租约获得独立令牌，支持嵌套和乱序释放。所有租约释放后恢复默认模式。非法枚举值抛出 `ArgumentOutOfRangeException`。 |
| `UnityPointerLockDriver` | `void Apply(PointerLockMode mode)` | 映射至 `Cursor.lockState` 和 `Cursor.visible`。仅 `Locked` 时隐藏光标。 |
| `PointerLockFocusWatcher` | `void Initialize(IPointerLockService service)` | 作为 `MonoBehaviour`，应用重新获得焦点时调用 `Reapply()`。由场景生命周期管理其对象。 |
| `UiPointerLockBridge` | `UiPointerLockBridge(IPointerLockService pointerLock)`；`IDisposable AcquireModalScope(string reason = "UI modal")` | 将 UI 模态生命周期映射为解锁租约，关闭模态时释放返回的令牌。 |

租约栈由独立令牌集合实现。释放任一层后，只要仍有其他解锁租约，光标就维持解锁状态。

```csharp
using System;
using LiteFramework.Input.Core;
using LiteFramework.Input.InputSystem;

public sealed class PointerLockExample : IDisposable
{
    private readonly PointerLockService _pointerLock =
        new PointerLockService(new UnityPointerLockDriver(), PointerLockMode.Locked);
    private readonly IDisposable _gameplayScope;

    public PointerLockExample() => _gameplayScope = _pointerLock.PushUnlockScope("启动菜单");

    public IDisposable OpenModal(string reason) => _pointerLock.PushUnlockScope(reason);

    public void EnterGameplay()
    {
        _gameplayScope.Dispose();
        _pointerLock.SetDefaultMode(PointerLockMode.Locked);
    }

    public void Dispose()
    {
        _gameplayScope.Dispose();
        _pointerLock.SetDefaultMode(PointerLockMode.Unlocked);
    }
}
```

UI Core 可用时，也可以创建 `UiPointerLockBridge`，并在窗口的模态生命周期开始和结束时分别获取及释放 `AcquireModalScope()` 返回的令牌。`PointerLockService` 本身不实现 `IDisposable`，由应用决定何时设置最终默认模式。
