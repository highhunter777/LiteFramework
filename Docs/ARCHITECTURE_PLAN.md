# LiteFramework 架构方案与施工批次表

日期：2026-12-11（迭代演进版，随实际使用持续调整）  
工作区：`E:\unityProject\LiteFramework`（Unity `2022.3.55f1c1` / URP 14）

## 1. 定位与核心设计原则

`LiteFramework` 兼具双重定位：
1. **多项目生产底座**：优先服务 `Test` 联机项目及后续多开新项目，通过标准 UPM 包实现跨项目复用与版本锁定。
2. **个人技术学习与工程沉淀库**：将持续学习的技术成果（GAS、多范式 UI、自研联机与 FishNet 适配等）规范化沉淀为可插拔 UPM 包。

### 核心硬红线
- **极简内核 + 面向契约（Port/Adapter）的编译期插拔**：显式组合根装配，禁止运行时反射黑盒与全局静态单例（`Singleton<T>`、`*.Instance`）。
- **扁平能力域命名（去 `.adapter.`）**：统一采用 `com.liteframework.<能力域>.<实现>`；资源统一命名 `Asset`（`IAssetService`、`AssetLease<T>`）。
- **包后缀约定**：独立纯接口能力可使用 `.contracts`；含可复用逻辑、基类或状态机的能力使用 `.core`。Core 内按领域组织源码，接口放在各自领域的 `Contracts/` 子目录。
- **异步策略（不造 `LiteTask`）**：纯 C# 层使用标准 `Task` / `ValueTask` + `CancellationToken`（低频流程用 `Task`，高频或可能同步命中缓存的读/加载接口用 `ValueTask<T>`）；`com.liteframework.async.unitask` 仅提供桥接扩展与便捷重载。
- **失败语义（C# 惯例）**：程序员错误与已关闭服务调用直接抛标准异常（`ArgumentNullException`、`InvalidOperationException`、`ObjectDisposedException`）；可预期外部失败抛带错误码的异常，并提供 `Try*` 非抛异常重载。
- **所有框架代码放 `Packages/`**：`Assets/` 仅放验证用 Sample 与孵化实验区 `Assets/Labs/`。
- **洁净室抽取**：不原地改 `Test`；不参考代码质量较差的 `My3D-Network`，`network.fishnet` 基于 `network.contracts` 与 FishNet 4 官方 API 全新实现。

---

## 2. 包分层与具体实现约定

### L0 必选底座（2 个包）
- `com.liteframework.core`（`noEngineReferences: true`，`references: []`）：
- Core runtime 按领域直接平铺在 `Runtime/` 下：Asset、Boot、Buffers、Clock、Command、Errors、Event、Flow、Fsm、Logging、Pool、Save、Scene、Scope、Serialization、Settings、Threading、Utils、Vfs。纯静态无状态工具统一放入 `Runtime/Utils/`。
- 各领域契约放在各自的 `<Domain>/Contracts/`：Core 的实现与契约统一使用 `LiteFramework.Core.<Domain>`。
- Core 的能力包括 `IAssetService`（异步 `ValueTask<AssetLease<T>> LoadAsync<T>` + `TryLoadAsync` + `ReleaseAll`，`where T : class`）、`AssetLease<T>`、`ISceneService`、`IVirtualFileSystem`（路径安全 + 字节/文本 + 目录操作 + `SafeRelativePath`）、`IDiskSpaceProbe`、`ITextSerializer`、`IBinarySerializer`、`ISettingService`、`ISaveStore`，以及 `BootPipeline`、`LifetimeScope`、`CommandBus`、`EventBus`、`LoggerFactory`、`SharedLoadCoordinator`、`SettingService` 和 `LocalVirtualFileSystem`。
- JSON 读写通过 `IVirtualFileSystem` + `ITextSerializer` 的扩展方法提供，不绑进文件系统接口。
- 状态机明确分两类：`LiteFramework.Core.Flow`（`FlowMachine<TId>` / `IFlow<TId>`，宏观异步应用流程）与 `LiteFramework.Core.Fsm`（`StateMachine` / `HierarchicalStateMachine`，零 GC 同步玩法状态机）。
- `com.liteframework.unity`（仅依赖 `core` + Unity 内置程序集）：
  - `AppHostBase : MonoBehaviour`（`[DefaultExecutionOrder(-1000)]`，显式 `ConfigureBoot`，零反射启动，驱动 `GameClock`、`MainThreadDispatcher` 和三种帧回调，通过根 `LifetimeScope` 逆序异步关停）、默认 `ResourcesAssetService`、`UnitySceneService`、`GameObjectPool`（组合 `AssetLease<GameObject>`）。
- `Editor/`（同属 `com.liteframework.unity`，仅 Editor）：`.asmdef` 依赖方向校验器、包规范检查与发版门禁。

底座采用三层拓扑 `Core → Unity → 平级可选插件 → 业务 App`。

### L1 ~ L3 可选能力插件包
- **L1 基础设施**：`async.unitask`、`asset.yooasset`、`hotupdate.hybridclr`、`serialization.newtonsoft`、`config.core`（含 `ConfigSnapshotService`）、`config.luban`、`input.inputsystem`（含 `PointerLockService`）、`platform.wechat`、`audio`、`localization`、`vfx`。
- **L2 可选架构范式**：
  - UI 家族：`ui.core`、`ui.ugui`、`ui.mvp`、`ui.mvvm`（`mvp` 与 `mvvm` 互相独立）。
  - 联机家族：`network.contracts`（纯 C# 零引擎）、`network.custom`（拆离 `Test/Shared` 自研栈）、`network.fishnet`（基于 FishNet 4 官方 API 全新实现）。
- **L3 玩法与学习沉淀**：`gameplay.gas`（内分纯 C# Core + Unity 适配，对接 `FixedStep`）；新课题先放 `Assets/Labs/<Topic>`，达标后毕业入包。

---

## 3. 施工批次表（按迭代推进）

| 批次 | 主题 | 核心交付物 | 验收门禁（Done） |
|---|---|---|---|
| **Batch 0 / 0.5** | 工程初始化、UnityPipeline 与纪律护栏 | `com.unity.pipeline`、`.agents/skills/`、`AGENTS.md` | **已完成** |
| **Batch 1** | L0 两包底座与三层校验规则 | `com.liteframework.core`、`com.liteframework.unity` | 1. Core `noEngineReferences: true` 且 `references: []`；<br>2. Unity 仅引用 Core 与 Unity 内置程序集；<br>3. 全套 EditMode 单测与 `Validate Packages` 全绿 |
| **Batch 2** | Unity 宿主与零依赖最小闭环（P0） | `com.liteframework.unity`、`Assets/Samples/MinimalApp` | 1. 零第三方包编译运行；<br>2. `MinimalApp` PlayMode 跑通启动 → 资源加载释放 → 优雅关停；<br>3. 测试与校验全绿 |
| **Batch 3** | L1 基础设施全量拆包 | `async.unitask`、`asset.yooasset`、`hotupdate.hybridclr`、`serialization.newtonsoft`、`config.core/luban`、`input.inputsystem`、`audio`/`localization`/`vfx` | 任一插件可独立移除不影响 L0 + `MinimalApp`；各适配器通过契约一致性测试 |
| **Batch 4** | L2 UI 家族（Core + UGUI + MVP/MVVM） | `ui.core`、`ui.ugui`、`ui.mvp`、`ui.mvvm`、`Assets/Samples/UIShowcase` | `mvp`/`mvvm` 互斥独立；PlayMode 跑通双范式与生命周期回收 |
| **Batch 5** | L2 联机家族（Contracts + 自研 + FishNet） | `network.contracts`、`network.custom`、`network.fishnet`、`Assets/Samples/NetShowcase` | `contracts` 纯 C#；`custom` 跑通纯 C# 仿真单测；`fishnet` 全新实现并跑通本地 Host+Client 连接重连 |
| **Batch 6** | L3 玩法能力与平台选件（GAS + 微信） | `gameplay.gas`、`platform.wechat`、`Assets/Samples/GasShowcase` | GAS 纯 C# 核心脱离 Unity 全测通过；Showcase 闭环通过 |
| **Batch 7** | 独立发版与 `Test` 联机项目回迁 | Git UPM 仓发版 + 外部空白联机工程验证 + `Test` 渐进回迁 | 外部工程 clean clone 拉包零报错运行；`Test` 无回归切入消费 |
