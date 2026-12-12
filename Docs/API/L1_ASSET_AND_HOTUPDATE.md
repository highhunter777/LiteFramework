# L1 资源与热更 API

[返回 API 总览](README.md) · [YooAsset](#yooasset-资源) · [HybridCLR](#hybridclr-热更) · [Editor 构建与导出](#editor-构建与导出)

## YooAsset 资源

包 `com.liteframework.asset.yooasset`，程序集和命名空间均为 `LiteFramework.Asset.YooAsset`。适配 YooAsset 3.0.5。业务可通过 L0 的 `IAssetService` 和 `ISceneService` 使用加载能力，资源包版本、清单、下载和缓存由 `YooAssetPackageHost` 管理。

| 配置 | 默认值 | 用途 |
| --- | --- | --- |
| `PackageName` | `"DefaultPackage"` | 对应 YooAsset 已配置的包名。一个已存在的同名包由其他调用方管理时，初始化抛出 `InvalidOperationException`。 |
| `PlayMode` | `EditorSimulate` | `EditorSimulate` 使用模拟构建目录，`Offline` 使用内置文件系统，`Host` 使用内置、缓存文件系统，`Web` 使用 Web 文件系统。 |
| `PrimaryCdnUrl`、`FallbackCdnUrl` | `null` | Host/Web 必须提供主地址，未配置备用地址时只提供主地址。地址为不带查询或片段的 HTTP(S) 根 URL。 |
| `TimeoutSeconds` | `60` | 请求版本及更新清单的超时，必须大于零。 |
| `MaxConcurrency`、`RetryCount` | `10`、`3` | 默认下载并发数大于零，重试次数非负。显式传并发的重载默认重试取常量 `DefaultRetryCount`。 |
| `FallbackToOfflineOnHostFailure` | `false` | 仅对 Host 初始化、版本或清单操作失败时尝试完整的内置 Offline 启动，取消和配置错误照常上抛。 |

可分别等待 `InitializeAsync`、`RequestVersionAsync` 和 `UpdateManifestAsync`，也可用 `InitializeAndUpdateManifestAsync` 一次完成这些阶段。开启 Host 离线回落后，此方法在 Host 操作失败时销毁失败包并从内置文件系统重新初始化、请求版本及加载清单。`ActivePlayMode` 和 `UsedOfflineFallback` 报告运行模式及本次启动结果。补丁计划绑定创建时的清单版本，同一计划只能启动一次。`tags = null` 或空数组表示全包下载，`HasDownloads` 可先判断是否需要下载。取消下载会请求停止 YooAsset 下载，其他包操作取消等待后可能仍在收尾。`ClearCacheAsync()` 清理未使用的 Bundle，`ClearCacheAsync(true)` 清理全部缓存 Bundle 和清单。应用退出前可调用 `MarkApplicationQuitting()`，宿主释放时会保留 YooAsset 包以供退出阶段最后几帧使用。主线程串行调用包操作，释放时先归还资源租约，再等待场景服务和资源包关闭。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`YooAssetPlayMode`](../../Packages/com.liteframework.asset.yooasset/Runtime/YooAssetPackageOptions.cs) | 资源包初始化模式，取值见签名。 |
| [`YooAssetPackageOptions`](../../Packages/com.liteframework.asset.yooasset/Runtime/YooAssetPackageOptions.cs) | 资源包名称、文件系统模式和下载默认值。 |
| [`YooAssetPackageHost`](../../Packages/com.liteframework.asset.yooasset/Runtime/YooAssetPackageHost.cs) | 持有资源包并管理启动、回落、缓存和退出生命周期。 |
| [`PatchDownloadHandle`](../../Packages/com.liteframework.asset.yooasset/Runtime/PatchDownloadHandle.cs) | 一次性下载计划，提供总数量、总字节数及异步进度。 |
| [`PatchDownloadProgress`](../../Packages/com.liteframework.asset.yooasset/Runtime/PatchDownloadHandle.cs) | 当前及总下载数量和字节数，`Progress` 为 YooAsset 报告的进度。 |
| [`YooAssetAssetService`](../../Packages/com.liteframework.asset.yooasset/Runtime/YooAssetAssetService.cs) | 按地址和类型共享加载。`T` 须派生自 `UnityEngine.Object`。`TryLoadAsync` 遇到资源缺失返回 `(false, null)`，`ReleaseAll` 关闭服务。 |
| [`YooAssetSceneService`](../../Packages/com.liteframework.asset.yooasset/Runtime/YooAssetSceneService.cs) | 单场景加载会切成活动场景并清理先前场景。叠加卸载按已跟踪场景处理，关闭时用 `DisposeAsync` 等待清理。 |

<details>
<summary>查看声明和签名</summary>

```text
public enum YooAssetPlayMode
    EditorSimulate, Offline, Host, Web

public sealed class YooAssetPackageOptions
    public const int DefaultMaxConcurrency = 10
    public const int DefaultRetryCount = 3
    public string PackageName { get; set; } = "DefaultPackage"
    public YooAssetPlayMode PlayMode { get; set; } = YooAssetPlayMode.EditorSimulate
    public string PrimaryCdnUrl { get; set; }
    public string FallbackCdnUrl { get; set; }
    public int TimeoutSeconds { get; set; } = 60
    public int MaxConcurrency { get; set; } = DefaultMaxConcurrency
    public int RetryCount { get; set; } = DefaultRetryCount
    public bool FallbackToOfflineOnHostFailure { get; set; } = false

public sealed class YooAssetPackageHost : IAsyncDisposable, IDisposable
    public ResourcePackage Package { get; }
    public YooAssetPlayMode ActivePlayMode { get; private set; }
    public bool UsedOfflineFallback { get; private set; }
    public async Task InitializeAsync(YooAssetPackageOptions options, CancellationToken ct = default)
    public async Task<string> InitializeAndUpdateManifestAsync(YooAssetPackageOptions options, CancellationToken ct = default)
    public async Task<string> RequestVersionAsync(CancellationToken ct = default)
    public async Task UpdateManifestAsync(string version, CancellationToken ct = default)
    public PatchDownloadHandle CreatePatchDownload(string[] tags = null)
    public PatchDownloadHandle CreatePatchDownload(string[] tags, int maxConcurrency, int retryCount = YooAssetPackageOptions.DefaultRetryCount)
    public PatchDownloadHandle CreatePatchDownload(int maxConcurrency, int retryCount = YooAssetPackageOptions.DefaultRetryCount)
    public async Task<bool> ClearCacheAsync(CancellationToken ct = default)
    public async Task<bool> ClearCacheAsync(bool clearAll, CancellationToken ct = default)
    public void MarkApplicationQuitting()
    public ValueTask DisposeAsync()
    public void Dispose()

public sealed class PatchDownloadHandle
    public int TotalDownloadCount { get; }
    public long TotalDownloadBytes { get; }
    public bool HasDownloads { get; }
    public async Task DownloadAsync(IProgress<PatchDownloadProgress> progress = null, CancellationToken ct = default)

public readonly struct PatchDownloadProgress
    public PatchDownloadProgress(int totalDownloadCount, int currentDownloadCount, long totalDownloadBytes, long currentDownloadBytes, float progress)
    public int TotalDownloadCount { get; }
    public int CurrentDownloadCount { get; }
    public long TotalDownloadBytes { get; }
    public long CurrentDownloadBytes { get; }
    public float Progress { get; }

public sealed class YooAssetAssetService : IAssetService, IDisposable
    public YooAssetAssetService(YooAssetPackageHost host)
    public async ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
    public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
    public void ReleaseAll()
    public void Dispose()

public sealed class YooAssetSceneService : ISceneService, IAsyncDisposable, IDisposable
    public YooAssetSceneService(YooAssetPackageHost host)
    public Task LoadSingleAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default)
    public Task LoadAdditiveAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default)
    public Task UnloadAdditiveAsync(AssetKey key, CancellationToken ct = default)
    public void ReleaseAll()
    public ValueTask DisposeAsync()
    public async void Dispose()
```

</details>

### 资源失败语义

| `LiteException.Code` | `Kind` | 含义 |
| --- | --- | --- |
| `asset.not-found` | `NotFound` | 资源地址不可用、类型不匹配或场景不可用。 |
| `yooasset.operation-failed` | `Unavailable` | 资源包操作或下载失败。 |
| `yooasset.asset-load-failed` | `Unavailable` | 资源句柄加载失败。 |
| `yooasset.scene-load-failed` | `Unavailable` | 场景句柄加载失败。 |

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Asset.YooAsset;
using LiteFramework.Core.Asset;
using UnityEngine;

public static class YooAssetExample
{
    public static async Task<string> ReadAsync(YooAssetPackageOptions options, AssetKey key,
        IProgress<PatchDownloadProgress> progress, CancellationToken ct)
    {
        await using var host = new YooAssetPackageHost();
        await host.InitializeAsync(options, ct);
        await host.UpdateManifestAsync(await host.RequestVersionAsync(ct), ct);
        var patch = host.CreatePatchDownload();
        if (patch.HasDownloads)
            await patch.DownloadAsync(progress, ct);

        using var assets = new YooAssetAssetService(host);
        using var lease = await assets.LoadAsync<TextAsset>(key, ct);
        return lease.Asset.text;
    }
}
```

### Editor 生成 YooAsset 资源键

在 YooAsset 收集器中配置资源包和分组后，执行 `LiteFramework/Assets/Generate AssetKeys (YooAsset)`。菜单按收集器的分组启用、过滤和地址规则为主资源生成键。生成的类型以包名和分组名组合分组，成员取资源文件名。例如，包 `DefaultPackage` 的 `UI` 分组内的 `Panel.prefab` 对应 `AssetKeys.DefaultPackage_UI.Panel`，可传给该资源包的 `YooAssetAssetService`。

键值优先使用收集规则给出的可寻址地址，地址为空时使用含扩展名的完整资源路径。若构建开启了 `ReplaceAssetPathWithAddress`，应保证主资源都有可寻址地址。未找到配置时，菜单在 Console 提示并退出。默认输出 `Assets/Scripts/Generated/AssetKeys.g.cs`，与 [Resources 生成菜单](L0_CORE_AND_UNITY.md#editor-资源键生成) 共用文件。

## HybridCLR 热更

包 `com.liteframework.hotupdate.hybridclr`，运行时程序集和命名空间均为 `LiteFramework.HotUpdate.HybridClr`。适配 HybridCLR 9.0.3，通过 `IAssetService` 读取 `TextAsset`。

| `HotUpdateOptions` | 默认值 | 含义 |
| --- | --- | --- |
| `ManifestKey` | `new AssetKey(HotUpdateManifest.DefaultFileName)` | 清单的完整资源键，默认指向 `HotUpdateManifest.json`。 |
| `AotMetadataPrefix` | `"AOT"` | AOT 文件的地址前缀。 |
| `HotUpdatePrefix` | `"HotUpdate"` | 热更 DLL 文件的地址前缀。 |
| `VerifySha256` | `true` | 加载前按清单校验文件内容摘要。 |
| `EntryTypeName` | `null` | 热更入口完整类型名，可用程序集限定名；也可在 `CreateEntry` 时传入。 |
| `FallbackDiskSlotDirectories` | `null` | 按优先级排列的本地槽目录。资源路径预检失败后，逐槽验证清单及所有程序集摘要。 |
| `FallbackAotMetadataDirectory` | `null` | 回滚槽共用的 AOT 元数据目录，省略时从选中的槽目录读取。 |

清单须包含 `AotMetadataAssemblies` 和 `HotUpdateAssemblies` 两个数组，数组可以为空。每项使用不带目录的 `*.dll.bytes` 文件名，同一列表内文件名按忽略大小写去重。`Sha256` 若填写须为 64 位十六进制字符。启用摘要校验时，缺少摘要也会导致校验失败。资源地址按 `前缀/文件名` 拼接，前缀为空时直接使用文件名。

Player 先读完并校验所有内容，再在 IL2CPP 下用 `HomologousImageMode.SuperSet` 补充 AOT 元数据，最后按清单顺序调用 `Assembly.Load`。资源预检失败且配置了本地槽时，服务会逐个验证槽清单、非空程序集内容和 SHA-256 摘要，完整通过后才应用程序集。`ActiveSource` 为 `assets` 或成功槽的完整路径。Editor 的默认 `LoadAsync` 直接标记加载完成，入口从 AppDomain 已载入的程序集解析。入口须实现请求的 `TEntry`，且是具有公开无参构造函数的具体类型。加载或清单校验失败可抛出 `InvalidDataException`，资源读取异常沿用底层契约。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`IHotUpdateService`](../../Packages/com.liteframework.hotupdate.hybridclr/Runtime/Contracts/IHotUpdateService.cs) | 加载热更内容，查询已加载程序集并创建入口。 |
| [`IHotUpdateEntry`](../../Packages/com.liteframework.hotupdate.hybridclr/Runtime/Contracts/IHotUpdateService.cs) | 业务入口接收应用提供的 IServiceProvider 和取消令牌。 |
| [`HybridClrHotUpdateService`](../../Packages/com.liteframework.hotupdate.hybridclr/Runtime/HybridClrHotUpdateService.cs) | 串行执行加载，成功后重复调用直接返回。构造时读取选项值。 |
| [`HotUpdateOptions`](../../Packages/com.liteframework.hotupdate.hybridclr/Runtime/HotUpdateOptions.cs) | 资源地址及入口选项。 |
| [`HotUpdateManifest`](../../Packages/com.liteframework.hotupdate.hybridclr/Runtime/HotUpdateManifest.cs) | 内容清单及解析入口。 |
| [`HotUpdateManifest.AssemblyFile`](../../Packages/com.liteframework.hotupdate.hybridclr/Runtime/HotUpdateManifest.cs) | 清单条目的文件名和摘要。 |

<details>
<summary>查看声明和签名</summary>

```text
public interface IHotUpdateService
    bool IsLoaded { get; }
    IReadOnlyList<Assembly> LoadedAssemblies { get; }
    Task LoadAsync(CancellationToken ct = default)
    TEntry CreateEntry<TEntry>(string entryTypeName = null) where TEntry : class, IHotUpdateEntry

public interface IHotUpdateEntry
    Task StartAsync(IServiceProvider context, CancellationToken ct = default)

public sealed class HybridClrHotUpdateService : IHotUpdateService
    public HybridClrHotUpdateService(IAssetService assets, HotUpdateOptions options, ILogger logger = null)
    public bool IsLoaded { get; private set; }
    public IReadOnlyList<Assembly> LoadedAssemblies { get; }
    public string ActiveSource { get; private set; }
    public async Task LoadAsync(CancellationToken ct = default)
    public TEntry CreateEntry<TEntry>(string entryTypeName = null) where TEntry : class, IHotUpdateEntry

public sealed class HotUpdateOptions
    public AssetKey ManifestKey { get; set; } = new AssetKey(HotUpdateManifest.DefaultFileName)
    public string AotMetadataPrefix { get; set; } = "AOT"
    public string HotUpdatePrefix { get; set; } = "HotUpdate"
    public bool VerifySha256 { get; set; } = true
    public string EntryTypeName { get; set; }
    public IReadOnlyList<string> FallbackDiskSlotDirectories { get; set; }
    public string FallbackAotMetadataDirectory { get; set; }

public sealed class HotUpdateManifest
    public const string DefaultFileName = "HotUpdateManifest.json"
    public AssemblyFile[] AotMetadataAssemblies = Array.Empty<AssemblyFile>()
    public AssemblyFile[] HotUpdateAssemblies = Array.Empty<AssemblyFile>()
    public static HotUpdateManifest Parse(string json)

public sealed class AssemblyFile
    public string FileName
    public string Sha256
```

</details>

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.HotUpdate.HybridClr;

public static class HotUpdateExample
{
    public static async Task StartAsync(IAssetService assets, IServiceProvider services,
        string entryTypeName, CancellationToken ct)
    {
        IHotUpdateService hotUpdate = new HybridClrHotUpdateService(assets,
            new HotUpdateOptions { EntryTypeName = entryTypeName });
        await hotUpdate.LoadAsync(ct);
        await hotUpdate.CreateEntry<IHotUpdateEntry>().StartAsync(services, ct);
    }
}
```

### Editor 构建与导出

程序集和命名空间均为 `LiteFramework.HotUpdate.HybridClr.Editor`。

| `HotUpdateBuildConfig` 字段 | 默认值 | 配置 |
| --- | --- | --- |
| `ManifestFileName` | `HotUpdateManifest.DefaultFileName` | 文件名须以 `.json` 结尾。 |
| `ManifestOutputDirectory` | `null` | 清单输出目录。 |
| `AotOutputDirectory` | `null` | 裁剪后 AOT 程序集字节文件输出目录。 |
| `HotUpdateOutputDirectory` | `null` | 热更程序集字节文件输出目录。 |
| `AdditionalAotAssemblies` | 空数组 | 合并进分析结果的 AOT DLL 文件名，例如 `mscorlib.dll`。 |

1. 在 HybridCLR 设置里启用 HybridCLR、配置要导出的热更程序集，并为同一个构建目标生成裁剪后的 AOT 程序集。
2. 从资产创建菜单 `LiteFramework/Hot Update Build Config` 创建配置。三个输出目录填 `Assets` 内的项目相对路径。
3. 选中配置后运行 `LiteFramework/Hot Update/Build and Export Selected Config`。工具编译目标 Player 脚本、按热更程序集依赖拓扑排序、收集 AOT 泛型引用并合并额外 AOT 项，导出 `.dll.bytes` 和含 SHA-256 的 JSON 清单。
4. 将文件交给所用的资源后端。若使用 YooAsset，在收集规则中让地址与 `ManifestKey` 和两个资源前缀保持一致，再构建资源包。

CI 使用 Unity 的 `-executeMethod LiteFramework.HotUpdate.HybridClr.Editor.HotUpdateBuildTools.BuildForCi -hotUpdateConfig Assets/路径/配置.asset`。菜单与 CI 都读取 Editor 当前的构建目标和 Development 设置，代码调用可显式传入 `BuildTarget` 和 `developmentBuild`。

| 类型与源码 | 契约与用途 |
| --- | --- |
| [`HotUpdateBuildConfig`](../../Packages/com.liteframework.hotupdate.hybridclr/Editor/HotUpdateBuildConfig.cs) | 提供导出文件名、目录和附加 AOT 列表。 |
| [`HotUpdateBuildTools`](../../Packages/com.liteframework.hotupdate.hybridclr/Editor/HotUpdateBuildTools.cs) | 编辑器菜单、CI 与代码调用共用构建导出流程。 |

<details>
<summary>查看声明和签名</summary>

```text
public sealed class HotUpdateBuildConfig : ScriptableObject
    public string ManifestFileName = HotUpdateManifest.DefaultFileName
    public string ManifestOutputDirectory
    public string AotOutputDirectory
    public string HotUpdateOutputDirectory
    public string[] AdditionalAotAssemblies = Array.Empty<string>()

public static class HotUpdateBuildTools
    public static void BuildForCi()
    public static void BuildAndExport(HotUpdateBuildConfig config, BuildTarget target, bool developmentBuild = false)
```

</details>
