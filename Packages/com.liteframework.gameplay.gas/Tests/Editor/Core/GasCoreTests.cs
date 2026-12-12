using System;
using System.Collections.Generic;
using LiteFramework.Core.Clock;
using LiteFramework.Gameplay.Gas.Core;
using NUnit.Framework;

namespace LiteFramework.Gameplay.Gas.Tests
{
    /// <summary>验证纯玩法核心的标签、数值、效果、技能和确定性步进。</summary>
    public sealed class GasCoreTests
    {
        private static readonly AttributeId Health = new("Health");
        private static readonly AttributeId Armor = new("Armor");
        private static readonly AttributeId Energy = new("Energy");

        [Test]
        public void HierarchicalTagsKeepIndependentSourceCounts()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag stun = registry.Register("State.Debuff.Stun");
            GameplayTag slow = registry.Register("State.Debuff.Slow");
            GameplayTag debuff = registry.Register("State.Debuff");
            GameplayTag state = registry.Register("State");
            Assert.That(registry.Register(stun.Name), Is.EqualTo(stun));
            Assert.That(registry.MatchesTag(stun, state), Is.True);
            Assert.That(registry.MatchesTag(state, stun), Is.False);
            Assert.That(registry.MatchesTag(stun, new GameplayTagRegistry().Register(stun.Name)), Is.False);
            Assert.Throws<ArgumentException>(() => registry.Register("State..Invalid"));

            var tags = new GameplayTagCountContainer(registry);
            var transitions = new List<int>();
            tags.TagCountChanged += (tag, count) => { if (tag == debuff) transitions.Add(count); };
            tags.AddTag(stun);
            tags.AddTag(stun);
            tags.AddTag(slow);
            tags.AddTag(debuff);
            Assert.That(tags.GetCount(debuff), Is.EqualTo(4));
            Assert.That(tags.GetExplicitCount(debuff), Is.EqualTo(1));
            Assert.That(tags.RemoveTag(stun), Is.True);
            Assert.That(tags.HasTag(stun), Is.True);
            Assert.That(tags.RemoveTag(stun), Is.True);
            Assert.That(tags.RemoveTag(stun), Is.False);
            Assert.That(tags.RemoveTag(debuff), Is.True);
            Assert.That(tags.GetCount(state), Is.EqualTo(1));
            Assert.That(transitions, Is.EqualTo(new[] { 1, 2, 3, 4, 3, 2, 1 }));
        }

        [Test]
        public void AttributesApplyStagesClampAndRestoreAfterRemoval()
        {
            var attributes = new ClampedAttributes();
            attributes.Register(Health, 10);
            using var core = new AbilitySystemCore(new GameplayTagRegistry(), attributes);
            var duration = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                new[] { Mod(Health, 3, AttributeModifierOp.AddFinal), Mod(Health, 2, AttributeModifierOp.Multiply), Mod(Health, 5) },
                duration: 1);
            Assert.That(core.TryApplyEffect(duration, out _), Is.True);
            Assert.That(attributes.Get(Health).CurrentValue, Is.EqualTo(33));
            var first = new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(Health, 80, AttributeModifierOp.Override) });
            var second = new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(Health, 120, AttributeModifierOp.Override) });
            core.TryApplyEffect(first, out ActiveGameplayEffectHandle firstHandle);
            core.TryApplyEffect(second, out ActiveGameplayEffectHandle secondHandle);
            Assert.That(attributes.Get(Health).CurrentValue, Is.EqualTo(100));
            Assert.That(core.RemoveEffect(secondHandle), Is.True);
            Assert.That(attributes.Get(Health).CurrentValue, Is.EqualTo(80));
            Assert.That(core.RemoveEffect(firstHandle), Is.True);
            core.Tick(1);
            Assert.That(attributes.Get(Health).BaseValue, Is.EqualTo(10));
            Assert.That(attributes.Get(Health).CurrentValue, Is.EqualTo(10));

            core.TryApplyEffect(new GameplayEffectDefinition(modifiers: new[] { Mod(Health, -12) }), out var instant);
            Assert.That(instant.IsValid, Is.False);
            Assert.That(attributes.Get(Health).BaseValue, Is.Zero);
            Assert.That(attributes.Get(Health).CurrentValue, Is.Zero);
        }

        [Test]
        public void CustomAggregatorQuantizesInstantAndPersistentModifiers()
        {
            var attributes = new AttributeSet(new QuarterUnitAggregator());
            attributes.Register(Health, 1);
            using var core = new AbilitySystemCore(new GameplayTagRegistry(), attributes);
            core.TryApplyEffect(new GameplayEffectDefinition(modifiers: new[] { Mod(Health, 0.4f) }), out _);
            Assert.That(attributes.Get(Health).BaseValue, Is.EqualTo(1.25f));
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(Health, 0.4f) }), out _);
            Assert.That(attributes.Get(Health).CurrentValue, Is.EqualTo(1.5f));
        }

        [Test]
        public void PeriodicDamageExecutesThroughExpiryWithOrderedCueEvents()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag cue = registry.Register("Cue.Damage.Burn");
            using var source = MakeSystem(registry, 11);
            using var target = MakeSystem(registry, 12);
            var events = new List<GameplayCueEvent>();
            target.CueTriggered += events.Add;
            var burn = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                new[] { Mod(Health, -5) }, duration: 1, period: 0.25f, cueTags: new[] { cue }, cueMagnitude: 5);

            target.TryApplyEffect(burn, out var handle, source);
            target.Tick(0.125f);
            Assert.That(target.Attributes.Get(Health).CurrentValue, Is.EqualTo(100));
            target.Tick(0.875f);
            Assert.That(target.Attributes.Get(Health).CurrentValue, Is.EqualTo(80));
            Assert.That(target.ActiveEffects, Is.Empty);
            Assert.That(events.ConvertAll(item => item.EventType), Is.EqualTo(new[]
            {
                GameplayCueEventType.OnActive, GameplayCueEventType.Executed, GameplayCueEventType.Executed,
                GameplayCueEventType.Executed, GameplayCueEventType.Executed, GameplayCueEventType.Removed
            }));
            foreach (GameplayCueEvent item in events)
            {
                Assert.That(item.CueTag, Is.EqualTo(cue));
                Assert.That(item.EffectHandle, Is.EqualTo(handle));
                Assert.That(item.SourceId, Is.EqualTo(11));
                Assert.That(item.TargetId, Is.EqualTo(12));
                Assert.That(item.Magnitude, Is.EqualTo(5));
            }
            target.TryApplyEffect(new GameplayEffectDefinition(cueTags: new[] { cue }), out _);
            Assert.That(events[6].EventType, Is.EqualTo(GameplayCueEventType.Executed));
            Assert.That(events[6].EffectHandle.IsValid, Is.False);
        }

        [TestCase(GameplayEffectStackingPolicy.AggregateBySource, 2)]
        [TestCase(GameplayEffectStackingPolicy.AggregateByTarget, 1)]
        [TestCase(GameplayEffectStackingPolicy.None, 4)]
        public void StackingHonorsSourceTargetCapAndDurationRefresh(GameplayEffectStackingPolicy policy, int count)
        {
            var registry = new GameplayTagRegistry();
            GameplayTag buff = registry.Register("State.Buff");
            using var first = MakeSystem(registry);
            using var second = MakeSystem(registry);
            using var target = MakeSystem(registry);
            var effect = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                new[] { Mod(Energy, 5) }, duration: 1, stackingPolicy: policy, maxStacks: 2,
                refreshDurationOnStack: true, grantedTags: new[] { buff });

            target.TryApplyEffect(effect, out var initial, first);
            target.Tick(0.5f);
            target.TryApplyEffect(effect, out var repeated, first);
            target.TryApplyEffect(effect, out _, first);
            target.TryApplyEffect(effect, out _, second);
            Assert.That(target.ActiveEffects.Count, Is.EqualTo(count));
            Assert.That(target.Tags.GetCount(buff), Is.EqualTo(count));
            Assert.That(target.Attributes.Get(Energy).CurrentValue,
                Is.EqualTo(policy == GameplayEffectStackingPolicy.None ? 30 :
                    policy == GameplayEffectStackingPolicy.AggregateBySource ? 25 : 20));
            Assert.That(initial == repeated, Is.EqualTo(policy != GameplayEffectStackingPolicy.None));
            target.Tick(0.75f);
            Assert.That(target.TryGetEffect(initial, out var active), Is.EqualTo(policy != GameplayEffectStackingPolicy.None));
            if (active != null)
            {
                Assert.That(active.StackCount, Is.EqualTo(2));
                Assert.That(active.RemainingDuration, Is.EqualTo(0.25f));
            }
            target.Tick(0.25f);
            Assert.That(target.ActiveEffects, Is.Empty);
            Assert.That(target.Tags.HasTag(buff), Is.False);
        }

        [Test]
        public void OngoingRequirementsPauseModifiersAndPeriodsUntilResumeAndDispel()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag enabled = registry.Register("State.Enabled");
            GameplayTag blocked = registry.Register("State.Blocked");
            GameplayTag poison = registry.Register("Effect.Debuff.Poison");
            GameplayTag debuff = registry.Register("Effect.Debuff");
            using var core = MakeSystem(registry);
            var armorBuff = new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(Armor, 10) }, ongoingRequiredTags: new[] { enabled });
            var dot = new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(Health, -2) }, period: 0.5f, effectTags: new[] { poison },
                applicationRequiredTags: new[] { enabled }, applicationBlockedTags: new[] { blocked },
                ongoingRequiredTags: new[] { enabled });

            core.TryApplyEffect(armorBuff, out var armorHandle);
            Assert.That(core.TryGetEffect(armorHandle, out var armor), Is.True);
            Assert.That(armor.IsSuspended, Is.True);
            Assert.That(core.TryApplyEffect(dot, out _), Is.False);
            core.Tags.AddTag(enabled);
            core.Tags.AddTag(blocked);
            Assert.That(core.TryApplyEffect(dot, out _), Is.False);
            core.Tags.RemoveTag(blocked);
            Assert.That(core.TryApplyEffect(dot, out var poisonHandle), Is.True);
            Assert.That(core.Attributes.Get(Armor).CurrentValue, Is.EqualTo(35));
            core.Tick(0.25f);
            core.Tags.RemoveTag(enabled);
            core.Tick(2);
            Assert.That(core.Attributes.Get(Armor).CurrentValue, Is.EqualTo(25));
            Assert.That(core.Attributes.Get(Health).CurrentValue, Is.EqualTo(100));
            core.Tags.AddTag(enabled);
            core.Tick(0.25f);
            Assert.That(core.Attributes.Get(Health).CurrentValue, Is.EqualTo(98));
            core.TryApplyEffect(new GameplayEffectDefinition(removeEffectsWithTags: new[] { debuff }), out _);
            Assert.That(core.TryGetEffect(poisonHandle, out _), Is.False);
            Assert.That(core.ActiveEffects.Count, Is.EqualTo(1));
            Assert.That(armor.RemainingDuration, Is.EqualTo(float.PositiveInfinity));
        }

        [Test]
        public void StaleAndForeignHandlesCannotRemoveEffects()
        {
            var registry = new GameplayTagRegistry();
            using var core = MakeSystem(registry);
            using var other = MakeSystem(registry);
            var effect = new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite);
            core.TryApplyEffect(effect, out var old);
            other.TryApplyEffect(effect, out var foreign);
            Assert.That(core.RemoveEffect(foreign), Is.False);
            Assert.That(core.RemoveEffect(old), Is.True);
            core.TryApplyEffect(effect, out var current);
            Assert.That(current.Id, Is.EqualTo(old.Id));
            Assert.That(current.Generation, Is.Not.EqualTo(old.Generation));
            Assert.That(core.RemoveEffect(old), Is.False);
            Assert.That(core.RemoveEffect(current), Is.True);
        }

        [Test]
        public void CustomExecutionUsesSourceAndTargetAttributes()
        {
            var registry = new GameplayTagRegistry();
            using var attacker = MakeSystem(registry);
            using var defender = MakeSystem(registry);
            attacker.Attributes.SetBaseValue(Energy, 50);
            var damage = new GameplayEffectDefinition(execution: new ArmorExecution());
            defender.TryApplyEffect(damage, out _, attacker);
            Assert.That(defender.Attributes.Get(Health).BaseValue, Is.EqualTo(60).Within(0.0001));
        }

        [Test]
        public void AbilityActivationCommitsCostCooldownOwnershipCancelAndBlock()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag mobility = registry.Register("Ability.Mobility");
            GameplayTag dash = registry.Register("Ability.Mobility.Dash");
            GameplayTag focus = registry.Register("Ability.Focus");
            GameplayTag cooldown = registry.Register("Cooldown.Focus");
            GameplayTag ready = registry.Register("State.Ready");
            GameplayTag stunned = registry.Register("State.Stunned");
            GameplayTag owning = registry.Register("State.Focusing");
            using var core = MakeSystem(registry);

            var movement = new TrackingAbility();
            var focusLogic = new TrackingAbility();
            var cost = new GameplayEffectDefinition(modifiers: new[] { Mod(Energy, -6) });
            var cooldownEffect = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                duration: 0.5f, grantedTags: new[] { cooldown });
            var movementHandle = core.GrantAbility(new GameplayAbilityDefinition(abilityTags: new[] { dash }), movement);
            var focusHandle = core.GrantAbility(new GameplayAbilityDefinition(abilityTags: new[] { focus },
                costEffect: cost, cooldownTag: cooldown, cooldownEffect: cooldownEffect,
                activationRequiredTags: new[] { ready }, activationBlockedTags: new[] { stunned },
                activationOwnedTags: new[] { owning }, blockAbilitiesWithTags: new[] { mobility },
                cancelAbilitiesWithTags: new[] { mobility }), focusLogic);

            Assert.That(core.TryActivateAbility(movementHandle), Is.True);
            Assert.That(core.TryActivateAbility(focusHandle), Is.False);
            core.Tags.AddTag(ready);
            core.Tags.AddTag(stunned);
            Assert.That(core.TryActivateAbility(focusHandle), Is.False);
            core.Tags.RemoveTag(stunned);
            focusLogic.Allowed = false;
            Assert.That(core.TryActivateAbility(focusHandle), Is.False);
            focusLogic.Allowed = true;
            Assert.That(core.CanAfford(cost), Is.True);
            Assert.That(core.TryActivateAbility(focusHandle), Is.True);
            Assert.That(core.Attributes.Get(Energy).BaseValue, Is.EqualTo(4));
            Assert.That(core.Tags.HasTag(cooldown), Is.True);
            Assert.That(core.Tags.HasTag(owning), Is.True);
            Assert.That(movement.Events, Is.EqualTo(new[] { "激活", "取消", "结束" }));
            Assert.That(core.TryActivateAbility(movementHandle), Is.False);
            core.Tick(0.25f);
            var ended = focusLogic.Context;
            Assert.That(ended.End(), Is.True);
            Assert.That(core.Tags.HasTag(owning), Is.False);
            core.Attributes.SetBaseValue(Energy, 10);
            Assert.That(core.TryActivateAbility(focusHandle), Is.False);
            core.Tick(0.25f);
            core.Attributes.SetBaseValue(Energy, 4);
            Assert.That(core.TryActivateAbility(focusHandle), Is.False);
            Assert.That(core.Attributes.Get(Energy).BaseValue, Is.EqualTo(4));
            core.Attributes.SetBaseValue(Energy, 10);
            Assert.That(core.TryActivateAbility(focusHandle), Is.True);
            Assert.That(ended.End(), Is.False);
            Assert.That(core.RevokeAbility(focusHandle), Is.True);
            Assert.That(core.Tags.HasTag(owning), Is.False);
            Assert.That(focusLogic.Events, Is.EqualTo(new[] { "激活", "步进", "结束", "激活", "取消", "结束" }));
        }

        [Test]
        public void FixedStepClockProducesIdenticalStateAndCueOrderAcrossFrameChunking()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag cue = registry.Register("Cue.Burn");
            var effect = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                new[] { Mod(Health, -1) }, duration: 0.5f, period: 0.125f, cueTags: new[] { cue });
            using var first = MakeSystem(registry);
            using var second = MakeSystem(registry);
            var firstEvents = new List<GameplayCueEventType>();
            var secondEvents = new List<GameplayCueEventType>();
            first.CueTriggered += item => firstEvents.Add(item.EventType);
            second.CueTriggered += item => secondEvents.Add(item.EventType);
            first.TryApplyEffect(effect, out _);
            second.TryApplyEffect(effect, out _);

            var clockA = new FixedStepClock(0.0625f);
            var clockB = new FixedStepClock(0.0625f);
            for (int i = 0; i < 4; i++) clockA.Advance(0.125f, first.Tick);
            for (int i = 0; i < 8; i++)
            {
                clockB.Advance(0.03125f, second.Tick);
                clockB.Advance(0.03125f, second.Tick);
            }

            Assert.That(clockA.TotalSteps, Is.EqualTo(8));
            Assert.That(clockB.TotalSteps, Is.EqualTo(8));
            Assert.That(first.Attributes.Get(Health).BaseValue, Is.EqualTo(96));
            Assert.That(second.Attributes.Get(Health).BaseValue, Is.EqualTo(96));
            Assert.That(secondEvents, Is.EqualTo(firstEvents));
        }

        [Test]
        public void DisposalCancelsAbilitiesAndRemovesCuesBeforeClosing()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag cue = registry.Register("Cue.Active");
            var system = MakeSystem(registry);
            GameplayTagCountContainer tags = system.Tags;
            var events = new List<GameplayCueEventType>();
            system.CueTriggered += item => events.Add(item.EventType);
            var logic = new TrackingAbility();
            system.TryActivateAbility(system.GrantAbility(new GameplayAbilityDefinition(), logic));
            system.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                cueTags: new[] { cue }), out _);

            system.Dispose();
            system.Dispose();

            Assert.That(logic.Events, Is.EqualTo(new[] { "激活", "取消", "结束" }));
            Assert.That(events, Is.EqualTo(new[] { GameplayCueEventType.OnActive, GameplayCueEventType.Removed }));
            Assert.Throws<ObjectDisposedException>(() => system.Tick(0.125f));
            Assert.Throws<ObjectDisposedException>(() => tags.HasTag(cue));
        }

        private static AbilitySystemCore MakeSystem(GameplayTagRegistry registry, int actor = 0)
        {
            var attributes = new AttributeSet();
            attributes.Register(Health, 100);
            attributes.Register(Armor, 25);
            attributes.Register(Energy, 10);
            return new AbilitySystemCore(registry, attributes, actor);
        }

        private static AttributeModifier Mod(AttributeId id, float value, AttributeModifierOp op = AttributeModifierOp.AddBase) =>
            new AttributeModifier(id, op, value);

        /// <summary>为测试属性设置基础值下限和当前值上限。</summary>
        private sealed class ClampedAttributes : AttributeSet
        {
            protected override float PreAttributeChange(AttributeId attribute, float currentValue) => Math.Min(100, currentValue);
            protected override float PostEffectExecute(AttributeId attribute, float baseValue) => Math.Max(0, baseValue);
        }

        /// <summary>使用四分之一单位模拟固定量化。</summary>
        private sealed class QuarterUnitAggregator : IAttributeAggregator
        {
            private readonly FloatAttributeAggregator _float = new();
            public float Aggregate(float baseValue, IReadOnlyList<AttributeModifier> modifiers) =>
                (float)Math.Floor(_float.Aggregate(baseValue, modifiers) * 4f) / 4f;
        }

        /// <summary>根据来源攻击力和目标护甲产生伤害修饰器。</summary>
        private sealed class ArmorExecution : IGameplayEffectExecution
        {
            public void Execute(in GameplayEffectExecutionContext context, ICollection<AttributeModifier> output)
            {
                float damage = context.SourceAttributes[Energy].CurrentValue;
                float armor = context.TargetAttributes[Armor].CurrentValue;
                output.Add(Mod(Health, -damage * 100f / (100f + armor)));
            }
        }

        /// <summary>记录技能生命周期以供断言。</summary>
        private sealed class TrackingAbility : IGameplayAbility
        {
            public readonly List<string> Events = new();
            public GameplayAbilityContext Context { get; private set; }
            public bool Allowed { get; set; } = true;
            public bool CanActivate(GameplayAbilityContext context) => Allowed;
            public void Activate(GameplayAbilityContext context) { Context = context; Events.Add("激活"); }
            public void Tick(GameplayAbilityContext context, float fixedDeltaTime) => Events.Add("步进");
            public void Cancel(GameplayAbilityContext context) => Events.Add("取消");
            public void End(GameplayAbilityContext context) => Events.Add("结束");
        }
    }
}
