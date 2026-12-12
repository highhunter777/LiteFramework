# LiteFramework Batch 3B（L1 收尾包）设计方案

本批次补齐 `Docs/ARCHITECTURE_PLAN.md` 中 Batch 3 剩余的 5 项 L1 能力，完成单机/客户端通用底座的完整闭环，为后续综合 Sample 与 Batch 5/6 铺路。

## 1. 架构硬约束（复核）
- `com.liteframework.core` 保持 `noEngineReferences: true`、零外部包依赖、纯 C# `Task`/`ValueTask`，严禁反向依赖 UniTask 或 Newtonsoft.Json。
- 新增纯 C# 契约包（`com.liteframework.config.core`）与现有纯 C# 包（`com.liteframework.input.core`）必须保持 `noEngineReferences: true`。
- 禁止全局单例、禁止运行时反射扫描注册、禁止复制 `My3D-Network` 代码。
- 所有框架 `.cs` 文件使用简洁中文 XML 文档注释（`/// <summary>...</summary>` 紧贴类型声明或特性上方），禁止英文 `// Responsibility:` 头部与 `"中文注释"` 占位符。

## 2. 包与功能清单

### 2.1 `com.liteframework.config.core`（新增，纯 C#）
- **定位**：配置加载与热更原子快照的通用抽象层，供上层业务与后续纯 C# 玩法包（如 GAS）解耦具体导表工具。
- **核心类型**：
  - `ConfigSnapshot<TConfig>`：不可变快照对象（`Value`、`DigestHex`、`Version`、`LoadedAtUtc`）。
  - `ConfigLoadResult<TConfig>`：配置源单次加载结果（`Value`、`DigestHex`）。
  - `IConfigSource<TConfig>`：异步配置源契约（`ValueTask<ConfigLoadResult<TConfig>> LoadAsync(CancellationToken ct = default)`）。
  - `IConfigSnapshotService<TConfig>`：统一快照读取与重载契约（`IsLoaded`、`Current`、`CurrentSnapshot`、`DigestHex`、`Reloaded` 事件、`LoadAsync`、`ReloadAsync`）。
  - `ConfigSnapshotService<TConfig>`：通用串行加载、校验与原子快照切换实现（支持可选 `IEventBus` 广播 `ConfigReloadedEvent<TConfig>`）。
- **与 `com.liteframework.config.luban` 对接**：
  - `com.liteframework.config.luban` 增加对 `com.liteframework.config.core` 的依赖；
  - `LubanConfigContainer<TTables>` 实现 `IConfigSnapshotService<TTables>`，保持全部既有公共签名与行为完全兼容。

### 2.2 `com.liteframework.async.unitask`（新增，Unity L1）
- **第三方底座**：将本地 `E:\unityProject\MyProject\Packages\com.cysharp.unitask`（`2.5.11`）嵌入式引入 `Packages/com.cysharp.unitask`。
- **定位**：在不污染 L0 `com.liteframework.core` 的前提下，为 Unity 业务层提供零 GC 的 UniTask 桥接。
- **核心类型**：
  - `UniTaskBridgeExtensions`：`Task`/`Task<T>`/`ValueTask`/`ValueTask<T>` ↔ `UniTask`/`UniTask<T>` 互转，以及 `GameObject` 销毁取消令牌与外部 `CancellationToken` 合并桥接。
  - `IUnityFrameWaiter` / `UnityFrameWaiter`：基于 `PlayerLoopTiming` 的 `NextFrameAsync`、`DelayFramesAsync`、`DelayAsync`、`WaitUntilAsync`。
  - `AssetServiceUniTaskExtensions`：为 `LiteFramework.Core.Asset.IAssetService` 提供 UniTask 扩展方法。
  - 条件编译桥接（`LiteFramework.Async.UniTask.UiBridge`，由 `com.liteframework.ui.core` 触发 `versionDefines`）：为 `IUiManager` 提供 UniTask 扩展方法。

### 2.3 `com.liteframework.serialization.newtonsoft`（新增，Unity L1）
- **第三方底座**：在 `Packages/manifest.json` 中显式声明 `"com.unity.nuget.newtonsoft-json": "3.2.1"`。
- **定位**：实现 `com.liteframework.core` 既有的 `ITextSerializer` / `IBinarySerializer` 与 `ISaveStore` 契约，提供开箱即用的 Unity 友好 JSON 序列化与原子本地存档。
- **核心类型**：
  - `NewtonsoftSerializerOptions` & `NewtonsoftJsonSerializer`（实现 `ITextSerializer` 与 `IBinarySerializer`）：支持美化/紧凑格式、默认忽略循环引用、可选安全类型白名单 `ISerializationBinder`、UTF-8 编解码。
  - `UnityNewtonsoftConverters`：内置 `Vector2`/`Vector3`/`Vector4`/`Quaternion`/`Color`/`Color32`/`Rect`/`Bounds` 转换器，避免 Newtonsoft 反射 `normalized`/`magnitude` 导致无限递归。
  - `AtomicFileSaveStore`（实现 `LiteFramework.Core.Save.ISaveStore`）：严格校验存档键防路径穿越；写入时先写 `.tmp` 并刷盘，再原子替换主档 `.sav` 并将上一份完好主档轮转为 `.bak`；读取时若主档缺失或损坏自动回退 `.bak`。
  - `SaveEnvelope<T>` & `JsonSaveService`：基于 `ISaveStore` + `ITextSerializer` 的类型化存档读写服务，内置 `SchemaVersion` 与可选版本迁移回调，支持损坏主档自动回退与原子覆盖。

### 2.4 `com.liteframework.vfx.unity`（新增，Unity L1）
- **定位**：直接复用 `com.liteframework.entity.unity` 的 `AssetPrefabPool`，薄封特效播放、挂点跟随与自动回收，不重复实现对象池。
- **核心类型**：
  - `VfxHandle`：带 `Id` + `Generation` 的值类型句柄，防止误停已复用的特效实例。
  - `VfxPlayRequest`：特效地址、世界坐标/旋转、挂点 `Transform`、是否跟随旋转、缩放、覆盖时长 `DurationOverride`。
  - `IVfxService` / `UnityVfxService`：`PlayAsync`、`Stop(VfxHandle, bool immediate = false)`、`StopAll(bool immediate = false)`、`IsAlive(VfxHandle)`、`ActiveCount`。
  - `VfxAutoRecycleAgent`：轻量组件，监测根节点及所有子节点 `ParticleSystem` 播放结束或到达 `DurationOverride` 后自动归还对象池；回收前统一执行 `Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear)` 消除二次取出残影。

### 2.5 `PointerLockService`（补入 `com.liteframework.input.core` + `com.liteframework.input.inputsystem`）
- **定位**：用租约栈模型统一管理 3D/FPS 玩法锁鼠与多 UI 弹窗解锁，彻底避免业务代码直接写 `Cursor.lockState` 互相覆盖。
- **核心类型**：
  - `com.liteframework.input.core`（保持 `noEngineReferences: true`）：
    - `PointerLockMode`（`Unlocked`、`Locked`、`Confined`）。
    - `IPointerLockDriver`（平台光标状态驱动契约）。
    - `IPointerLockService`（`DefaultMode`、`EffectiveMode`、`ActiveUnlockCount`、`SetDefaultMode`、`IDisposable PushUnlockScope(string reason = null)`、`Reapply()`）。
    - `PointerLockService`：纯 C# 租约栈实现（只要存在任意未释放的 UnlockScope，生效模式强制为 `Unlocked`；全部释放后自动恢复 `DefaultMode`，支持防重复 `Dispose`）。
  - `com.liteframework.input.inputsystem`：
    - `UnityPointerLockDriver : IPointerLockDriver`：映射到 `Cursor.lockState` 与 `Cursor.visible`。
    - `PointerLockFocusWatcher`：轻量 MonoBehaviour，监听 `OnApplicationFocus(true)` 自动调用 `IPointerLockService.Reapply()` 恢复切屏后的锁鼠状态。
    - `LiteFramework.Input.UiBridge`：补充与 UI 模态状态联动的辅助桥接（如 `UiPointerLockBridge`）。

## 3. 验收标准
1. 全部 5 项均包含完整中文 XML 注释，无 `"中文注释"` 与 `Responsibility:` 残留。
2. `com.liteframework.config.core` 与 `com.liteframework.input.core` 严格保持 `noEngineReferences: true`；`com.liteframework.core` 零新增依赖。
3. EditMode（纯同步 `void` NUnit 测试方法）与 PlayMode 测试全绿，覆盖快照原子切换、Luban 兼容、UniTask 桥接与取消、Unity 结构体 JSON 往返、原子存档 `.bak` 损坏回退与版本迁移、VFX 播放/自动回收/Generation 防误停、PointerLock 租约栈与多弹窗释放恢复。
4. `Validate Packages` 0 错误 0 警告。
