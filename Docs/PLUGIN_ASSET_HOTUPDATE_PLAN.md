# L1 插件包评审与设计方案：资源与热更（YooAsset / HybridCLR）

> **总基调**：严禁照搬 `Test` 旧代码；所有契约、运行时与 Editor 工具按 YooAsset 3.0.5 / HybridCLR 9.0.3 主流工业界标准重新设计实现。所有源码仅使用中文 XML 文档注释（`/// <summary>...</summary>`）写在类型声明上方。

## 一、包划分与依赖边界（两个平级 L1 可选包）

| 包名 | 依赖 | 定位 |
| :--- | :--- | :--- |
| **`com.liteframework.asset.yooasset`** | `com.liteframework.core`、`com.liteframework.unity`、`com.tuyoogame.yooasset` (`3.0.5`) | YooAsset 资源加载、场景加载与分步热更管线 |
| **`com.liteframework.hotupdate.hybridclr`** | `com.liteframework.core`、`com.liteframework.unity`、`com.code-philosophy.hybridclr` (`9.0.3`) | 基于 Core `IAssetService` 的 AOT 元数据补充、热更 DLL 拓扑加载与入口启动（不直接依赖 YooAsset 包） |

### 第三方嵌入式包来源
- 直接从 `E:\unityProject\Test\Packages\` 迁移本地嵌入式包至 `E:\unityProject\LiteFramework\Packages\`：
  - `com.tuyoogame.yooasset`（`3.0.5`，依赖 `com.unity.scriptablebuildpipeline`）
  - `com.code-philosophy.hybridclr`（`9.0.3`）

---

## 二、`com.liteframework.asset.yooasset` 设计（对标 YooAsset 3.x 主流实践）

### 不照搬 `Test` 的核心问题
1. 剔除 `UniTask` 强绑定；使用纯 C# `Task` / `ValueTask` 桥接 YooAsset `AsyncOperationBase` / `AssetHandle` / `SceneHandle`，并通过 `CancellationToken.Register` 真正支持中途取消。
2. 剔除黑盒 `InitializeAsync()`：将初始化与热更下载解耦为可由业务 Boot Flow 自由编排的显式阶段。
3. 剔除框架层擅自静默回落离线模式（是否允许离线回落由业务层决定）。
4. 剔除 `ContentGeneration`、`IContentLocationCatalog`、旧 `UnloadSingleAsync`、编辑器 `Adopted` hack 与硬编码静态日志。
5. 暂不实现自定义加密/解密服务接口。

### 核心类型（命名空间 `LiteFramework.Asset.YooAsset`）
- `YooAssetPlayMode`：`EditorSimulate` / `Offline` / `Host` / `Web`。
- `YooAssetPackageOptions`：包名（默认 `"DefaultPackage"`）、运行模式、主备 CDN URL、超时与并发/重试参数。
- `PatchDownloadProgress`（`readonly struct`）：总文件数、已完成数、总字节数、已下载字节数、归一化进度。
- `PatchDownloadHandle`：暴露 `TotalDownloadCount`、`TotalDownloadBytes`、`HasDownloads`、`DownloadAsync(IProgress<PatchDownloadProgress> progress = null, CancellationToken ct = default)`，便于业务弹窗确认大小与展示进度条。
- `YooAssetPackageHost`（实现 `IAsyncDisposable` / `IDisposable`）：
  - `InitializeAsync(YooAssetPackageOptions options, CancellationToken ct = default)`
  - `RequestVersionAsync(CancellationToken ct = default)` → `Task<string>`
  - `UpdateManifestAsync(string version, CancellationToken ct = default)` → `Task`
  - `CreatePatchDownload(string[] tags = null, int maxConcurrency = 10, int retryCount = 3)` → `PatchDownloadHandle`
  - `ClearCacheAsync(CancellationToken ct = default)` → `Task<bool>`
  - `Package`（`ResourcePackage` 只读属性，供同包 `YooAssetAssetService` / `YooAssetSceneService` 使用）
- `YooAssetAssetService : IAssetService, IDisposable`：基于 `SharedLoadCoordinator<(string Location, Type AssetType), AssetHandle>` 与 `AssetLease<T>`，释放时调用 `AssetHandle.Release()`。
- `YooAssetSceneService : ISceneService, IDisposable`：对齐新版 `ISceneService`（`LoadSingleAsync` / `LoadAdditiveAsync` / `UnloadAdditiveAsync` / `ReleaseAll`，支持 `IProgress<float>`，取消时等加载结束并卸载场景）。
- `YooAssetOperationExtensions`（internal）：`AsTask(this AsyncOperationBase / AssetHandle / SceneHandle, CancellationToken ct)`，正确响应中途取消。

---

## 三、`com.liteframework.hotupdate.hybridclr` 设计（对标 HybridCLR 9.x 主流实践）

### 不照搬 `Test` 的核心问题
1. 彻底消灭 `File.ReadAllBytes(Application.streamingAssetsPath)`（Android `.apk` 必炸）；**AOT 补充元数据 DLL 与热更 DLL 全部统一通过 `IAssetService`（加载 `TextAsset`）读取**。
2. 剔除全局静态单例 `HotUpdateLoader` / `ClientEntryLoader` 与所有 `LiteGame` 硬编码程序集名/入口类名。

### 核心类型（命名空间 `LiteFramework.HotUpdate.HybridClr`）
- `Contracts/IHotUpdateService.cs`：`IHotUpdateService`（`LoadAsync(CancellationToken ct = default)`、`IsLoaded`、`LoadedAssemblies`）与 `IHotUpdateEntry`（热更程序集统一入口契约，如 `StartAsync(IServiceProvider / object context, CancellationToken ct)` 或无参/轻量入口）。
- `HotUpdateManifest`：可序列化清单模型（`AotMetadataAssemblies`、`HotUpdateAssemblies`，每项含 `FileName`、`Sha256`）。
- `HotUpdateOptions`：清单资源路径、AOT 目录前缀、热更目录前缀、是否开启 SHA-256 校验、入口类型限定名（可选）。
- `HybridClrHotUpdateService : IHotUpdateService`：
  - 构造注入 `IAssetService`、`HotUpdateOptions`、`ILogger`（可选）；
  - 非 Editor 环境下：先经 `IAssetService` 读取 `HotUpdateManifest` → 读取并可选校验 SHA-256 → 在 `#if ENABLE_IL2CPP` 下按清单调用 `RuntimeApi.LoadMetadataForAOTAssembly(..., HomologousImageMode.SuperSet)` → 按拓扑顺序 `Assembly.Load`；
  - 提供 `CreateEntry<TEntry>(string entryTypeName)` 统一反射实例化入口并做类型校验（AOT 侧唯一反射点）。
- `Editor/`（`LiteFramework.HotUpdate.HybridClr.Editor.asmdef`）：
  - `HotUpdateBuildConfig`（`ScriptableObject`）：配置清单文件名、AOT/Hot 导出目录（指向 YooAsset 收集目录），零硬编码游戏程序集名；
  - `HotUpdateBuildTools`：直接读取 `HybridCLRSettings.instance`，提供菜单与静态 CI 入口：编译热更 DLL、用 `dnlib` 拓扑排序并生成带 SHA-256 的 `HotUpdateManifest`、收集 AOT 补充元数据并导出 `*.dll.bytes` 到指定目录。

---

## 四、架构校验与验收门禁
1. 更新 `PackageArchitectureValidator`（如需要），确保 L1 包遵守依赖边界（可依赖 `com.liteframework.core`、`com.liteframework.unity` 及对应官方三方包，L0 包不得反向依赖 L1，两个 L1 包互不依赖）。
2. 为两个 L1 包补齐 EditMode 单元测试（含清单解析/SHA-256 校验/拓扑排序/假 `IAssetService` 加载流程/选项与状态校验等），并提供最小验证示例或测试覆盖。
3. 通过 Unity Pipeline（`--project-path "E:\unityProject\LiteFramework"`，端口 `17801`）完成 `recompile_status` 零错误、EditMode 全绿、PlayMode 全绿、`Validate Packages` PASS（0 errors, 0 warnings）。
