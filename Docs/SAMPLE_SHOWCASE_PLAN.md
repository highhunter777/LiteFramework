# LiteFramework 完整组合 Sample（`Assets/Samples/FrameworkShowcase`）设计方案

本 Sample 将仓库全部已落地的 **17 个 `com.liteframework.*` 包（L0 → L1 → L2 → L3）** 串成一个可直接在 Unity Editor 打开场景点 Play 交互、同时具备全自动 PlayMode 端到端集成测试的完整闭环演示工程。

## 1. 目录与程序集约束
- 位置：`Assets/Samples/FrameworkShowcase/`
- 运行时程序集：`LiteFramework.Samples.FrameworkShowcase.asmdef`（放 `Assets/Samples/`，绝不反向污染 `Packages/`；`PackageArchitectureValidator` 保持 0 错 0 警）。
- 场景：`Assets/Samples/FrameworkShowcase/Scenes/FrameworkShowcase.unity`（打开即点 Play，零 Missing Script / Missing Reference）。
- PlayMode 端到端测试：`Assets/Samples/FrameworkShowcase/Tests/Runtime/LiteFramework.Samples.FrameworkShowcase.PlayModeTests.asmdef`。
- 所有 Sample `.cs` 文件同样遵守中文 XML 文档注释规范，严禁全局单例与运行时反射扫描。

## 2. 全栈闭环串联清单（17 包联动）
1. **L0 组合根（`FrameworkShowcaseAppHost : AppHostBase`）**：
   - 通过 `BootPipeline` + `LifetimeScope` 显式装配全部服务并按逆序优雅关停；
   - 接入 `ResourcesAssetService`、`GameClock`、`FixedStepClock`、`EventBus`、`CommandBus`、`SettingService`、`LoggerFactory`。
2. **L1 Config + Localization**：
   - `ConfigSnapshotService<ShowcaseConfig>` 支持一键热重载配置快照（版本号递增 + 事件刷新）；
   - `LocalizationService` 支持 `zh-CN` / `en-US` 一键热切，驱动全部 UI 文案实时更新。
3. **L1 Serialization + 原子存档**：
   - `NewtonsoftJsonSerializer` + `AtomicFileSaveStore` + `JsonSaveService`；
   - 支持保存/读取当前战局与设置快照，并提供“模拟主档损坏 → 自动从 `.bak` 恢复”演示按钮与测试断言。
4. **L1 Audio + Input + PointerLock + UI 条件桥接**：
   - `AudioService` + `UnityAudioBackend`（使用运行时合成安全短音效，零外部音频资源依赖）+ `UiAudioFeedbackSink`/`UiAudioLifecycleHook`；
   - `InputContextStack` + `InputRouter` + `PointerLockService`（打开设置弹窗自动申请解锁租约，关闭自动恢复）。
5. **L1 Entity + Pool + VFX + UniTask**：
   - `EntityService` + `AssetPrefabPool` + `UnityEntityViewFactory` 生成并池化复用场内木桩/受击标靶实体；
   - `UnityVfxService` 播放技能与受击粒子特效并自动回收；
   - 使用 `UniTaskBridgeExtensions`（`AsUniTask`、`UnityFrameWaiter`、`LinkToDestroy`）编排异步演示流程。
6. **L2 UI（UGUI + MVP + MVVM + DOTween + 循环列表）**：
   - **主 HUD（MVVM）**：实时绑定玩家/目标 HP & Mana、GAS 活动标签与冷却、网络 RTT/加密状态，以及 `UguiRecycledListView` 实时事件日志；
   - **设置/存档弹窗（MVP + DOTween 过渡）**：中英语言切换、配置热刷、原子存档保存/损坏回退恢复、弱网模拟开关；
   - 配套 `Asset.YooAsset` / `HotUpdate.HybridCLR` 启动状态诊断条（展示可选适配器就绪状态而不阻塞无远端服务器时的本地一键运行）。
7. **L2 Network（AES-GCM 加密本地回环）**：
   - 使用 `InMemoryNetworkPair`（可切换延迟/丢包弱网）+ `SecureEnvelopeClientTransport` / `SecureEnvelopeServerTransport`（AES-GCM）+ `CustomNetworkSession` + `NetworkDispatcher`；
   - 客户端技能操作封装为网络消息发往本地回环服务端，经加密传输与分发后驱动目标 GAS 结算并回传日志与 RTT 观测。
8. **L3 GAS + CueBridge**：
   - 玩家与木桩目标各持 `AbilitySystemHost`（由 `FixedStepClock` 确定性步进）；
   - 3 个完整技能演示：
     - **重击（Strike）**：消耗 Mana + 冷却 CD + `IGameplayEffectExecution` 护甲减伤 + 瞬发受击 Cue；
     - **灼烧（Burn）**：`HasDuration` + `Period` DOT + 叠层刷新 + 持续火焰 VFX Cue（到期/驱散自动停特效）；
     - **净化（Cleanse）**：`RemoveEffectsWithTags` 驱散灼烧并回复生命；
   - 通过 `GameplayCueRouter` + `GasCueMediaBridge` 自动驱动 `IVfxService` 与 `IAudioService`。

## 3. 验收门禁
1. `FrameworkShowcase.unity` 场景打开无任何报错/缺失引用，支持直接 Play 交互。
2. PlayMode 端到端集成测试完整跑通上述 8 大链路并验证优雅关停零泄漏。
3. 全仓库编译 0 errors、全量 EditMode + PlayMode 全绿、`Validate Packages` 0 errors / 0 warnings。
