# L3 Gameplay Ability System

包 `com.liteframework.gameplay.gas` 为角色提供标签、属性、效果、技能及表现提示能力，运行时按角色独立装配。包依赖 `com.liteframework.core` 与 `com.liteframework.unity`。

## 运行时程序集

- `LiteFramework.Gameplay.Gas.Core` 是纯 C# 程序集，`noEngineReferences: true` 且 `references: []`。标签由 `GameplayTagRegistry` 显式注册，`GameplayTag` 保留注册表身份，`GameplayTagCountContainer` 管理显式计数和父标签匹配。属性由 `AttributeId`、`AttributeValue`、`AttributeModifier`、`AttributeModifierOp`、`IAttributeAggregator`、`FloatAttributeAggregator` 和可继承的 `AttributeSet` 管理。效果配置与运行实例分别由 `GameplayEffectDefinition`、`ActiveGameplayEffect` 和 `ActiveGameplayEffectHandle` 表示，自定义公式实现 `IGameplayEffectExecution`。技能配置、授权实例、句柄和生命周期接口分别为 `GameplayAbilityDefinition`、`GameplayAbilitySpec`、`GameplayAbilitySpecHandle`、`IGameplayAbility` 与 `GameplayAbilityContext`。`GameplayCueEvent` 与 `GameplayCueEventType` 延迟报告效果提示。`AbilitySystemCore` 将以上状态按固定步长推进。
- `LiteFramework.Gameplay.Gas.Unity` 提供 `AbilitySystemHost`、`GameplayCueRouter` 与 `GasDebugSnapshot`。宿主可使用注入的 `FixedStepClock` 将 Unity `FixedUpdate` 转换为确定性步进。
- `LiteFramework.Gameplay.Gas.CueBridge` 提供 `GasCueBinding` 和 `GasCueMediaBridge`。程序集通过 `versionDefines` 检测 Audio、Entity/VFX 能力；仅在相应符号和程序集可用时编译，并通过注入的 `IVfxService`、`IAudioService` 播放媒体。将此桥接加入 App asmdef 前，需确保对应可选包存在。

## 纯 C# 确定性战斗循环

以下完整类型展示层级标签、属性钳制、伤害执行、持续伤害、冷却和消耗配置。循环使用 `FixedStepClock.Advance` 驱动 GAS，示例代码可放入引用 Core 与 GAS Core 的 C# 程序集中。

```csharp
using System.Collections.Generic;
using LiteFramework.Core.Clock;
using LiteFramework.Gameplay.Gas.Core;

public sealed class CombatAttributes : AttributeSet
{
    public static readonly AttributeId Health = new AttributeId("Health");
    public static readonly AttributeId Mana = new AttributeId("Mana");
    public static readonly AttributeId Armor = new AttributeId("Armor");

    public CombatAttributes() : base()
    {
        Register(Health, 100f);
        Register(Mana, 50f);
        Register(Armor, 10f);
    }

    protected override float PreAttributeChange(AttributeId attribute, float currentValue)
    {
        if (attribute == Health) return Clamp(currentValue, 0f, 100f);
        if (attribute == Mana) return Clamp(currentValue, 0f, 50f);
        return currentValue;
    }

    protected override float PostEffectExecute(AttributeId attribute, float baseValue)
    {
        if (attribute == Health) return Clamp(baseValue, 0f, 100f);
        if (attribute == Mana) return Clamp(baseValue, 0f, 50f);
        return baseValue;
    }

    private static float Clamp(float value, float min, float max) =>
        value < min ? min : value > max ? max : value;
}

public sealed class ArmorDamage : IGameplayEffectExecution
{
    public void Execute(in GameplayEffectExecutionContext context,
        ICollection<AttributeModifier> output)
    {
        float raw = context.SourceAttributes[CombatAttributes.Health].CurrentValue;
        float armor = context.TargetAttributes[CombatAttributes.Armor].CurrentValue;
        float damage = raw - armor;
        if (damage < 0f) damage = 0f;
        output.Add(new AttributeModifier(CombatAttributes.Health,
            AttributeModifierOp.AddBase, -damage));
    }
}

public sealed class CombatAbility : IGameplayAbility
{
    public bool CanActivate(GameplayAbilityContext context) => true;
    public void Activate(GameplayAbilityContext context) { }
    public void Tick(GameplayAbilityContext context, float fixedDeltaTime) { }
    public void Cancel(GameplayAbilityContext context) { }
    public void End(GameplayAbilityContext context) { }
}

public static class CombatLoopExample
{
    public static float Run()
    {
        var tags = new GameplayTagRegistry();
        GameplayTag damageTag = tags.Register("Effect.Damage");
        GameplayTag dotTag = tags.Register("Effect.Damage.Dot");
        GameplayTag cueDamage = tags.Register("Cue.Damage");
        GameplayTag cooldown = tags.Register("Ability.Fire.Cooldown");
        var attributes = new CombatAttributes();
        using var system = new AbilitySystemCore(tags, attributes, actorId: 1);
        using var enemy = new AbilitySystemCore(tags, new CombatAttributes(), actorId: 2);

        var damage = new GameplayEffectDefinition(
            effectTags: new[] { damageTag }, cueTags: new[] { cueDamage },
            execution: new ArmorDamage());
        var dot = new GameplayEffectDefinition(
            GameplayEffectDurationPolicy.HasDuration,
            duration: 3f, period: 1f,
            effectTags: new[] { dotTag }, cueTags: new[] { cueDamage },
            execution: new ArmorDamage());
        var cost = new GameplayEffectDefinition(modifiers: new[]
        {
            new AttributeModifier(CombatAttributes.Mana, AttributeModifierOp.AddBase, -5f)
        });
        var cooldownEffect = new GameplayEffectDefinition(
            GameplayEffectDurationPolicy.HasDuration,
            duration: 2f, grantedTags: new[] { cooldown });
        var ability = new GameplayAbilityDefinition(
            abilityTags: new[] { tags.Register("Ability.Fire") },
            costEffect: cost, cooldownTag: cooldown, cooldownEffect: cooldownEffect);
        GameplayAbilitySpecHandle abilityHandle = system.GrantAbility(ability, new CombatAbility());
        system.TryActivateAbility(abilityHandle);
        enemy.TryApplyEffect(damage, out _, system);
        enemy.TryApplyEffect(dot, out _, system);

        var clock = new FixedStepClock(1f / 10f);
        clock.Advance(0.5f, system.Tick);
        clock.Advance(0.5f, enemy.Tick);
        return enemy.Attributes.Get(CombatAttributes.Health).CurrentValue;
    }
}
```

`ArmorDamage` 此处以来源 Health 作为伤害输入，展示 Execution 从来源/目标快照读取属性并追加目标修饰器。生产项目可改为独立的攻击属性。瞬时效果的 `TryApplyEffect` 会返回成功但句柄保持无效；限时/无限效果会返回有效句柄。周期伤害在效果生效期间随 `Tick` 执行。

## Unity 宿主与媒体提示

以下组件代码放在引用 GAS Core、GAS Unity、GAS CueBridge 及对应 Audio/VFX 程序集的 Unity 运行时程序集内。组件持有宿主、路由和桥接的释放顺序，示例中 Cue 标签注册在 GAS 标签注册表中。

```csharp
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Clock;
using LiteFramework.Gameplay.Gas.Core;
using LiteFramework.Gameplay.Gas.CueBridge;
using LiteFramework.Gameplay.Gas.Unity;
using LiteFramework.Vfx.Unity;
using UnityEngine;

public sealed class GasPresentationExample : MonoBehaviour
{
    [SerializeField] private Transform cueAnchor;

    private AbilitySystemHost _host;
    private GameplayCueRouter _router;
    private GasCueMediaBridge _bridge;

    public void Initialize(IVfxService vfx, IAudioService audio)
    {
        var registry = new GameplayTagRegistry();
        GameplayTag cue = registry.Register("Cue.Combat.Hit");
        _host = gameObject.AddComponent<AbilitySystemHost>();
        _host.Initialize(registry, actorId: 10, clock: new FixedStepClock());
        _router = new GameplayCueRouter(_host.Core);
        _bridge = new GasCueMediaBridge(_router,
            new[] { new GasCueBinding(cue, new AssetKey("Vfx/Combat/Hit"), "combat.hit") },
            vfx, audio, cueAnchor);
    }

    private void OnDestroy()
    {
        _bridge?.Dispose();
        _router?.Dispose();
    }
}
```

`GameplayCueRouter` 优先匹配完整标签，未注册时沿已注册父标签向上查找最近监听者。`GasCueMediaBridge` 在 `OnActive` 时为持续句柄跟踪播放，并按 `GasCueBinding.StopOnRemoved` 配置在 `Removed` 停止媒体。`VfxAssetKey` 使用 `AssetKey`，默认值表示省略特效。`AudioCueId` 是字符串音效标识。每个绑定至少提供一种媒体。调用方负责注入已配置的服务和场景锚点。
