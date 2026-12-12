# LiteFramework Batch 6（L3 玩法能力：`com.liteframework.gameplay.gas`）设计方案

本批次落地单 UPM 包、多 `.asmdef` 的 **`com.liteframework.gameplay.gas`**（`platform.wechat` 暂缓）。默认使用标准 `float` 数值并预留定点数扩展点，同时通过可选 `CueBridge` 子程序集按需对接 `IVfxService` 与 `IAudioService`。

## 1. 包结构与架构硬约束
- **包路径**：`Packages/com.liteframework.gameplay.gas`
- **子程序集拓扑**：
  1. `Runtime/Core/LiteFramework.Gameplay.Gas.Core.asmdef`：**`noEngineReferences: true`**，仅依赖 `LiteFramework.Core`。
  2. `Runtime/Unity/LiteFramework.Gameplay.Gas.Unity.asmdef`：依赖 `LiteFramework.Core`、`LiteFramework.Unity`、`LiteFramework.Gameplay.Gas.Core`。
  3. `Runtime/CueBridge/LiteFramework.Gameplay.Gas.CueBridge.asmdef`：可选条件编译桥接，通过 `versionDefines` 检测 `com.liteframework.entity`（`LITEFRAMEWORK_HAS_ENTITY`）与 `com.liteframework.audio`（`LITEFRAMEWORK_HAS_AUDIO`），零强制耦合。
- 严禁全局单例、严禁运行时反射扫描、严禁参考 `My3D-Network`。
- 所有框架 `.cs` 文件使用简洁中文 XML 文档注释（`/// <summary>...</summary>` 紧贴类型声明或 `[Attribute]` 上方），零 `"中文注释"` 与 `Responsibility:` 残留。

## 2. Core 核心子系统（纯 C#，`noEngineReferences: true`）

### 2.1 层级标签（`GameplayTag`）
- `GameplayTag`：轻量值类型（`Id` + 规范层级名，如 `State.Debuff.Stun`、`Ability.Skill.Dash`、`Cue.Hit.Fire`）。
- `GameplayTagRegistry`：显式注册标签与父子层级，预计算祖先 ID 链，支持零 GC `MatchesTag(tag, parent)`。
- `GameplayTagCountContainer`：引用计数容器（多 Buff 同授一标签，移除其一不误清其他来源；变更触发 `TagCountChanged`）。

### 2.2 属性系统与定点数扩展点（`AttributeSet`）
- `AttributeId`、`AttributeValue`（`BaseValue`、`CurrentValue`）、`AttributeSet`（显式声明属性集合、支持 `PreAttributeChange` 与 `PostEffectExecute` 钳制钩子）。
- **多段聚合管线**：`AddBase` → `Multiply` → `AddFinal` → `Override`。
- **定点数扩展点（默认零开销 `float`）**：
  - 提供 `IAttributeAggregator`（默认 `FloatAttributeAggregator`，可替换为定点数/自定义量化聚合器，如 `Q16.16` 截断或确定性舍入）与 `IGameplayEffectExecution`（自定义伤害/公式执行器，允许业务侧用定点数算完再写回），同时 `AbilitySystemCore` 暴露确定性 `Tick(float fixedDeltaTime)` 与按帧步进友好状态（所有持续时间/周期计时器均为显式状态，不读取 `DateTime`/`UnityEngine.Time`）。

### 2.3 效果系统（`GameplayEffect` / GE）
- `GameplayEffectDurationPolicy`：`Instant`、`HasDuration`、`Infinite`。
- `GameplayEffectStackingPolicy`：`None`、`AggregateBySource`、`AggregateByTarget`（含 `MaxStacks`、`RefreshDurationOnStack`）。
- `AttributeModifier`、`GameplayEffectDefinition`、`ActiveGameplayEffect`、`ActiveGameplayEffectHandle`（带 Generation 防误删）。
- 标签条件与驱散：`ApplicationRequiredTags`、`ApplicationBlockedTags`、`OngoingRequiredTags`（不满足时暂停修饰器与周期触发，满足后恢复）、`GrantedTags`、`RemoveEffectsWithTags`、`CueTags`。
- `IGameplayEffectExecution`：自定义公式计算口子（如护甲减伤、暴击公式）。

### 2.4 技能系统（`GameplayAbility` / GA）
- `GameplayAbilityDefinition`、`GameplayAbilitySpecHandle`、`GameplayAbilitySpec`、`IGameplayAbility`（`CanActivate`、`Activate`、`Tick`、`Cancel`、`End`）与 `GameplayAbilityContext`。
- 完整激活管线：
  1. 校验 `CostEffect`（消耗资源是否足够，支持 `CanAfford` 预检）与 `CooldownTag`（冷却标签是否在冷却中）；
  2. 校验 `ActivationRequiredTags` / `ActivationBlockedTags` 与当前激活技能的 `BlockAbilitiesWithTags`；
  3. 激活时扣除消耗、施加冷却 GE、授予 `ActivationOwnedTags`、取消带 `CancelAbilitiesWithTags` 的正在运行技能；
  4. `End` 或 `Cancel` 时自动回收 `ActivationOwnedTags` 并清理运行态。

### 2.5 表现事件与宿主核心（`GameplayCue` + `AbilitySystemCore`）
- `GameplayCueEventType`（`OnActive`、`Executed`、`Removed`）、`GameplayCueEvent`（`CueTag`、`EventType`、`Magnitude`、`SourceId`、`TargetId`）。
- `AbilitySystemCore`：统一托管 `GameplayTagCountContainer`、`AttributeSet`、生效 GE 列表、已授予/激活 GA、以及 `CueTriggered` 事件，提供确定性 `Tick(float fixedDeltaTime)`（直接对接 `com.liteframework.core` 的 `FixedStepClock`）。

## 3. Unity 适配与可选 `CueBridge`
- **`LiteFramework.Gameplay.Gas.Unity`**：
  - `AbilitySystemHost : MonoBehaviour`：持有 `AbilitySystemCore`，驱动 `FixedUpdate` / `FixedStepClock` 步进与 `OnDestroy` 清理。
  - `GameplayCueRouter`：按 `GameplayTag` 注册/分发 Unity 侧表现回调（支持层级父标签兜底）。
  - `GasDebugSnapshot`：只读诊断快照（标签计数、属性 Base/Current、生效 GE 剩余时间与叠层、激活中 GA）。
- **`LiteFramework.Gameplay.Gas.CueBridge`（条件编译）**：
  - `GasCueBinding`（描述某 `GameplayTag` 对应的 `VfxAddress`、`AudioCueId`、是否随 `Removed` 自动停止持续特效/音效）与 `GasCueMediaBridge`：根据 `versionDefines` 自动将 `GameplayCueEvent` 路由到 `IVfxService`（`com.liteframework.entity`）与 `IAudioService`（`com.liteframework.audio`）。

## 4. 验收门禁
1. `LiteFramework.Gameplay.Gas.Core.asmdef` 严格 `noEngineReferences: true`，`PackageArchitectureValidator` 纳入校验并 0 错 0 警。
2. EditMode 纯 C# 确定性单测覆盖：层级 Tag 匹配与引用计数、属性多段聚合与钳制、自定义 `IAttributeAggregator`（模拟定点量化扩展点）、Instant/Duration/Period DOT/Infinite/叠层与刷新/`OngoingRequiredTags` 挂起恢复/驱散、`IGameplayEffectExecution` 护甲公式、GA 消耗+冷却+互斥打断+阻塞、GameplayCue 触发顺序与 `FixedStepClock` 步进。
3. PlayMode 测试覆盖：`AbilitySystemHost` 生命周期、`GameplayCueRouter` 分发，以及 `GasCueMediaBridge` 联动 `IVfxService` / `IAudioService`。
4. 全仓库编译 0 错、EditMode + PlayMode 全绿、中文注释扫描零违规。
