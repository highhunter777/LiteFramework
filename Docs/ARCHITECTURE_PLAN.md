# LiteFramework 架构方案与施工批次表

日期：2026-12-11（迭代演进版，随实际使用持续调整）  
工作区：`E:\unityProject\LiteFramework`（Unity `2022.3.55f1c1` / URP 14）

## 1. 定位与核心设计原则

`LiteFramework` 兼具双重定位：
1. **多项目生产底座**：优先服务 `Test` 联机项目及后续多开新项目，通过标准 UPM 包实现跨项目复用与版本锁定。
2. **个人技术学习与工程沉淀库**：将持续学习的技术成果（GAS、多范式 UI、自研联机与 FishNet 适配等）规范化沉淀为可插拔 UPM 包。

### 核心硬红线
- **极简内核 + 面向契约（Port/Adapter）的编译期插拔**：显式组合根装配，禁止运行时反射黑盒与全局静态单例（`Singleton<T>`、`*.Instance`）。
- **扁平能力域命名（去 `.adapter.`）**：合并的能力域使用 `com.liteframework.<能力域>`，独立实现与第三方适配器使用 `com.liteframework.<能力域>.<实现>`；资源统一命名 `Asset`（`IAssetService`、`AssetLease<T>`）。
- **单 UPM 包、多程序集**：同一能力域的契约、纯 C# 核心与 Unity 实现共同发布，分别由 `.asmdef` 定义编译边界。Core 内按领域组织源码，接口放在各自领域的 `Contracts/` 子目录。
- **异步策略（不造 `LiteTask`）**：纯 C# 层使用标准 `Task` / `ValueTask` + `CancellationToken`（低频流程用 `Task`，高频或可能同步命中缓存的读/加载接口用 `ValueTask<T>`）；`com.liteframework.async.unitask` 仅提供桥接扩展与便捷重载。
- **失败语义（C# 惯例）**：程序员错误与已关闭服务调用直接抛标准异常（`ArgumentNullException`、`InvalidOperationException`、`ObjectDisposedException`）；可预期外部失败抛带错误码的异常，并提供 `Try*` 非抛异常重载。
- **所有框架代码放 `Packages/`**：`Assets/` 仅放验证用 Sample 与孵化实验区 `Assets/Labs/`。
- **洁净室抽取**：不原地改 `Test`；不参考代码质量较差的 `My3D-Network`，`network.fishnet` 基于 `LiteFramework.Network.Contracts` 与 FishNet 4 官方 API 全新实现。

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

### 当前可选能力包（14 个）

| 层级 | UPM 包 | 运行时程序集 |
|---|---|---|
| L1 | `com.liteframework.asset.yooasset` | `LiteFramework.Asset.YooAsset` |
| L1 | `com.liteframework.async.unitask` | `LiteFramework.Async.UniTask`、`LiteFramework.Async.UniTask.UiBridge` |
| L1 | `com.liteframework.audio` | `LiteFramework.Audio.Core`、`LiteFramework.Audio.Unity`、`LiteFramework.Audio.UiBridge` |
| L1 | `com.liteframework.config` | `LiteFramework.Config.Core`、`LiteFramework.Config.Luban` |
| L1 | `com.liteframework.entity` | `LiteFramework.Entity.Core`、`LiteFramework.Entity.Unity`、`LiteFramework.Vfx.Unity` |
| L1 | `com.liteframework.hotupdate.hybridclr` | `LiteFramework.HotUpdate.HybridClr` |
| L1 | `com.liteframework.input` | `LiteFramework.Input.Core`、`LiteFramework.Input.InputSystem`、`LiteFramework.Input.UiBridge` |
| L1 | `com.liteframework.localization` | `LiteFramework.Localization.Core`、`LiteFramework.Localization.Unity` |
| L1 | `com.liteframework.serialization.newtonsoft` | `LiteFramework.Serialization.Newtonsoft` |
| L1 | `com.liteframework.tween.dotween` | `LiteFramework.Tween.Dotween` |
| L2 | `com.liteframework.network` | `LiteFramework.Network.Contracts`、`LiteFramework.Network.Custom` |
| L2 | `com.liteframework.ui` | `LiteFramework.UI.Core`、`LiteFramework.UI.Ugui` |
| L2 | `com.liteframework.ui.mvp` | `LiteFramework.UI.Mvp` |
| L2 | `com.liteframework.ui.mvvm` | `LiteFramework.UI.Mvvm` |

合并包把不同运行时程序集放在独立的 `Runtime/<程序集分区>/` 子目录中，Editor 程序集放在 `Editor/`。同一测试模式下有多个程序集时，各自保留独立子目录。原有程序集名称保持不变。

`LiteFramework.Core`、各合并包的 `*.Core`、`LiteFramework.Network.Contracts` 和 `LiteFramework.Network.Custom` 均保留 `noEngineReferences: true`。同包依赖也按程序集校验，Unity 实现可以依赖本域的纯 C# 核心，`Vfx.Unity` 可以依赖 `Entity.Unity`，`Network.Custom` 可以依赖 `Network.Contracts`。MVP 与 MVVM 各自依赖 `com.liteframework.ui`，保持独立选装。Audio、Input 与 UniTask 的 UI 桥接通过检测该包的 `versionDefines` 启用。

项目清单显式列出 16 个 LiteFramework 包。YooAsset、HybridCLR、Luban、UniTask 与 DOTween 通过各自的嵌入式第三方底座解析。Newtonsoft.Json 由 Unity 包注册表提供。

L2 的 FishNet 适配计划使用 `network.fishnet`。L3 玩法能力 `gameplay.gas` 计划按纯 C# 核心与 Unity 适配分程序集，对接 `FixedStep`。微信平台适配 `platform.wechat` 同属后续计划。新课题先放 `Assets/Labs/<Topic>`，达标后毕业入包。

---

## 3. 施工批次表（按迭代推进）

| 批次 | 主题 | 核心交付物 | 验收门禁（Done） |
|---|---|---|---|
| **Batch 0 / 0.5** | 工程初始化、UnityPipeline 与纪律护栏 | `com.unity.pipeline`、`.agents/skills/`、`AGENTS.md` | **已完成** |
| **Batch 1** | L0 两包底座与三层校验规则 | `com.liteframework.core`、`com.liteframework.unity` | 1. Core `noEngineReferences: true` 且 `references: []`；<br>2. Unity 仅引用 Core 与 Unity 内置程序集；<br>3. 全套 EditMode 单测与 `Validate Packages` 全绿 |
| **Batch 2** | Unity 宿主与零依赖最小闭环（P0） | `com.liteframework.unity`、`Assets/Samples/MinimalApp` | 1. 零第三方包编译运行；<br>2. `MinimalApp` PlayMode 跑通启动 → 资源加载释放 → 优雅关停；<br>3. 测试与校验全绿 |
| **Batch 3** | L1 基础设施能力包 | `async.unitask`、`asset.yooasset`、`hotupdate.hybridclr`、`serialization.newtonsoft`、`config`、`input`、`audio`、`localization`、`entity`、`tween.dotween` | 任一插件可独立移除不影响 L0 + `MinimalApp`；各适配器通过契约一致性测试 |
| **Batch 4** | L2 UI 家族（Core + UGUI + MVP/MVVM） | `ui`、`ui.mvp`、`ui.mvvm`、`Assets/Samples/UIShowcase` | `mvp`/`mvvm` 独立选装；PlayMode 跑通双范式与生命周期回收 |
| **Batch 5** | L2 联机家族（Contracts + 自研 + FishNet） | `network`、`network.fishnet`、`Assets/Samples/NetShowcase` | `contracts` 纯 C#；`custom` 跑通纯 C# 仿真单测；`fishnet` 全新实现并跑通本地 Host+Client 连接重连 |
| **Batch 6** | L3 玩法能力与平台选件（GAS + 微信） | `gameplay.gas`、`platform.wechat`、`Assets/Samples/GasShowcase` | GAS 纯 C# 核心脱离 Unity 全测通过；Showcase 闭环通过 |
| **Batch 7** | 独立发版与 `Test` 联机项目回迁 | Git UPM 仓发版 + 外部空白联机工程验证 + `Test` 渐进回迁 | 外部工程 clean clone 拉包零报错运行；`Test` 无回归切入消费 |
