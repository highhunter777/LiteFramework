# Phase 0：`Test` 工程回迁前置生产补强方案

在将 `E:\unityProject\Test` 渐进迁移到 `LiteFramework` 之前，先在框架侧补齐 3 个已验证的真机与战斗生产缺口，避免迁移后能力倒退。所有改动均保持向后兼容，不破坏现有公开 API。

## 1. VFS Android `File.Replace` 降级（`com.liteframework.core`）
- 文件：`Packages/com.liteframework.core/Runtime/Vfs/LocalVirtualFileSystem.cs`
- 在原子提交 `Commit(string temporary, string target)` 中捕获 `NotSupportedException` / `PlatformNotSupportedException`（覆盖 Android Mono 文件系统不支持 `File.Replace` 的场景），降级执行 `File.Delete(target)` + `File.Move(temporary, target)`；`IOException` / `UnauthorizedAccessException` 仍按既有逻辑包装为 `VfsErrorCodes.IoFailure` 上抛。
- 抽取可测试的内部提交接缝（或内部委托），在 `com.liteframework.core/Tests/Editor/` 新增单测验证 `File.Replace` 抛 `NotSupportedException` 时成功降级且目标文件内容完整。

## 2. YooAsset 离线回落与退出防闪紫 + HybridCLR 本地槽回滚
### 2.1 `com.liteframework.asset.yooasset`
- `YooAssetPackageOptions` 新增：`public bool FallbackToOfflineOnHostFailure { get; set; } = false;`（默认关闭，不破坏既有单测）。
- `YooAssetPackageHost` 新增：
  - `public YooAssetPlayMode ActivePlayMode { get; private set; }` 与 `public bool UsedOfflineFallback { get; private set; }`。
  - `public void MarkApplicationQuitting()`：退出时跳过 `DestroyPackageAsync` 与 `RemovePackage`，防止关窗最后 1~2 帧材质失联闪紫（同时检查 `Application.exitCancellationToken.IsCancellationRequested`）。
  - `public async Task<string> InitializeAndUpdateManifestAsync(YooAssetPackageOptions options, CancellationToken ct = default)`：执行初始化 + 请求版本 + 加载清单；当 `options.PlayMode == YooAssetPlayMode.Host && options.FallbackToOfflineOnHostFailure` 且远端步骤失败（非取消）时，自动销毁失败的 Host 包并回落 `YooAssetPlayMode.Offline` 重试完整流程，成功后置 `UsedOfflineFallback = true` 并返回离线清单版本。
  - `public Task<bool> ClearCacheAsync(bool clearAll, CancellationToken ct = default)`：保留既有 `ClearCacheAsync(CancellationToken)`（清理未使用包），`clearAll: true` 时清理全部缓存包与清单文件供坏包自愈。
- 在 `YooAssetAdapterTests.cs` 补充 `MarkApplicationQuitting`、`FallbackToOfflineOnHostFailure` 选项校验等单测。

### 2.2 `com.liteframework.hotupdate.hybridclr`
- `HotUpdateOptions` 新增：
  - `public IReadOnlyList<string> FallbackDiskSlotDirectories { get; set; }`（按优先级排列的本地回滚槽目录，例如 `hot` → `hot.previous` → `hot.builtin`）。
  - `public string FallbackAotMetadataDirectory { get; set; }`（本地槽回滚时使用的 AOT 元数据目录，可为空）。
- `HybridClrHotUpdateService` 新增：
  - `public string ActiveSource { get; private set; }`（主资源路径加载成功为 `"assets"`，回落本地槽成功为对应槽目录路径）。
  - 主路径 `PrepareAsync` 失败（非取消，且尚未开始 `ApplyAssemblies` 变更进程程序集）且配置了 `FallbackDiskSlotDirectories` 时，依次对每个存在目录执行磁盘预检（读取 `ManifestFileName`、校验全部程序集非空且满足 SHA256 校验，发现损坏或缺失自动跳过尝试下一槽）；任一槽通过预检即提交加载并记录 `ActiveSource`，全部失败则抛异常。
- 在 `HybridClrHotUpdateTests.cs` 补充测试：主路径失败 → 槽 1 SHA256 损坏跳过 → 槽 2 预检通过成功加载且 `ActiveSource` 正确。

## 3. VFX 同屏预算、归属批量回收与可选世界时钟（`com.liteframework.entity`）
- 文件：`Packages/com.liteframework.entity/Runtime/Vfx/UnityVfxService.cs`
- 新增 `public enum VfxOverflowPolicy { Reject, RecycleOldest }` 与 `public sealed class VfxServiceOptions`：
  - `public int MaxActive { get; set; } = 0;`（`0` 表示无上限，保持向后兼容）。
  - `public VfxOverflowPolicy OverflowPolicy { get; set; } = VfxOverflowPolicy.RecycleOldest;`
  - `public GameClock Clock { get; set; }`（可选世界时钟；注入后特效定时到期跟随 `Clock.ElapsedSeconds` 推进，世界暂停时自动冻结到期，未注入则沿用 `Time.unscaledTime`）。
- `VfxPlayRequest` 构造函数末尾追加可选参数 `object owner = null` 并暴露 `public object Owner { get; }`。
- `IVfxService` 新增 `void StopAll(object owner, bool immediate = false);`；`UnityVfxService` 新增重载构造函数 `UnityVfxService(IAssetService assets, Transform poolParent = null, VfxServiceOptions options = null)`（保留既有两参构造兼容），暴露 `int RejectedCount`、`int AutoRecycledCount`，维护按 `owner` 的索引并在 `Stop`/`Recycle`/`Dispose` 时完整清理。
- 在 `VfxPlayModeTests.cs` 补充测试：`MaxActive` + `Reject`、`MaxActive` + `RecycleOldest`、`StopAll(owner)` 精准回收、以及 `GameClock` 暂停冻结到期。

## 4. 文档同步
- 同步更新 `Docs/API/L0_CORE_AND_UNITY.md`、`Docs/API/L1_ASSET_AND_HOTUPDATE.md`、`Docs/API/L1_INPUT_AND_ENTITY.md`。
