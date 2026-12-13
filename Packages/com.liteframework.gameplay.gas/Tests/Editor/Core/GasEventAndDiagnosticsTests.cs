using System;
using System.Collections.Generic;
using LiteFramework.Gameplay.Gas.Core;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace LiteFramework.Gameplay.Gas.Tests
{
    public sealed class GasEventAndDiagnosticsTests
    {
        private static readonly AttributeId Resource = new("Resource");

        [Test]
        public void GameplayEventMatchesParentsOnceAndChecksNormalActivationRules()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag parent = registry.Register("Event.Hit");
            GameplayTag child = registry.Register("Event.Hit.Fire");
            GameplayTag blocked = registry.Register("State.Blocked");
            GameplayTag cooldown = registry.Register("Cooldown.Hit");
            using var source = new AbilitySystemCore(registry);
            using var core = MakeSystem(registry, 10f);
            var contextObject = new object();
            var eventData = new GameplayEventData(child, source, core, 2.5f, contextObject, 7);
            var ability = new RecordingAbility { Allowed = false };
            core.GrantAbility(new GameplayAbilityDefinition(
                triggerEventTags: new[] { parent, child },
                costEffect: new GameplayEffectDefinition(modifiers: new[] { Mod(AttributeModifierOp.AddBase, -5f) }),
                cooldownTag: cooldown,
                cooldownEffect: new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                    duration: 1f, grantedTags: new[] { cooldown }),
                activationBlockedTags: new[] { blocked }), ability);
            var childOnly = new RecordingAbility();
            core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { child }), childOnly);
            core.SendGameplayEvent(new GameplayEventData(parent));
            Assert.That(childOnly.Activations, Is.Zero);
            core.SendGameplayEvent(eventData);
            Assert.That(childOnly.Activations, Is.EqualTo(1));
            Assert.That(ability.Activations, Is.Zero);
            Assert.That(ability.CheckedContext.HasTriggerEvent, Is.True);
            ability.Allowed = true;

            core.Tags.AddTag(blocked);
            core.SendGameplayEvent(eventData);
            Assert.That(ability.Activations, Is.Zero);
            Assert.That(core.Attributes.Get(Resource).BaseValue, Is.EqualTo(10f));
            core.Tags.RemoveTag(blocked);

            core.SendGameplayEvent(eventData);
            Assert.That(ability.Activations, Is.EqualTo(1));
            Assert.That(ability.CheckedContext.TriggerEvent.EventTag, Is.EqualTo(child));
            GameplayEventData payload = ability.LastContext.TriggerEvent;
            Assert.That(payload.Instigator, Is.SameAs(source));
            Assert.That(payload.Target, Is.SameAs(core));
            Assert.That(payload.Magnitude, Is.EqualTo(2.5f));
            Assert.That(payload.Context, Is.SameAs(contextObject));
            Assert.That(payload.ContextId, Is.EqualTo(7));
            core.SendGameplayEvent(eventData);
            Assert.That(ability.Activations, Is.EqualTo(1));
            Assert.That(core.Attributes.Get(Resource).BaseValue, Is.EqualTo(5f));

            core.Tick(1f);
            core.SendGameplayEvent(eventData);
            Assert.That(ability.Activations, Is.EqualTo(2));
            core.Tick(1f);
            core.SendGameplayEvent(eventData);
            Assert.That(ability.Activations, Is.EqualTo(2));
            Assert.That(core.Attributes.Get(Resource).BaseValue, Is.Zero);
        }

        [Test]
        public void ReentrantEventsUseStableGrantOrderAndDrainAfterCues()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag first = registry.Register("Event.First");
            GameplayTag followup = registry.Register("Event.Followup");
            GameplayTag fromCue = registry.Register("Event.FromCue");
            GameplayTag cue = registry.Register("Cue.Effect");
            using var core = new AbilitySystemCore(registry);
            var calls = new List<string>(8);
            var cueEffect = new GameplayEffectDefinition(cueTags: new[] { cue });
            var followupData = new GameplayEventData(followup);
            GameplayAbilitySpecHandle revoked = default;
            core.CueTriggered += _ =>
            {
                calls.Add("cue");
                core.SendGameplayEvent(new GameplayEventData(fromCue));
            };
            core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { first }),
                new RecordingAbility
                {
                    OnActivate = context =>
                    {
                        calls.Add("first");
                        core.RevokeAbility(revoked);
                        core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { first, followup }),
                            new RecordingAbility { OnActivate = _ => calls.Add("new") });
                        core.SendGameplayEvent(followupData);
                        core.TryApplyEffect(cueEffect, out _);
                        calls.Add("committed");
                    }
                });
            revoked = core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { first }),
                new RecordingAbility { OnActivate = _ => calls.Add("revoked") });
            core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { first }),
                new RecordingAbility { OnActivate = _ => calls.Add("second") });
            core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { fromCue }),
                new RecordingAbility { OnActivate = _ => calls.Add("fromCue") });

            core.SendGameplayEvent(new GameplayEventData(first));
            Assert.That(calls, Is.EqualTo(new[] { "first", "committed", "second", "cue", "new", "fromCue" }));
        }

        [Test]
        public void EventDuringTickStartsAfterStepAndOldContextCannotEndNewActivation()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag tag = registry.Register("Event.Step");
            using var core = new AbilitySystemCore(registry);
            var eventData = new GameplayEventData(tag);
            var sender = new RecordingAbility
            {
                EndImmediately = false,
                OnTick = context => context.System.SendGameplayEvent(eventData)
            };
            var receiver = new RecordingAbility { EndImmediately = false };
            core.TryActivateAbility(core.GrantAbility(new GameplayAbilityDefinition(), sender));
            core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { tag }), receiver);
            Assert.That(sender.LastContext.HasTriggerEvent, Is.False);
            core.Tick(0.25f);
            Assert.That(receiver.Activations, Is.EqualTo(1));
            Assert.That(receiver.Ticks, Is.Zero);

            GameplayAbilityContext oldContext = receiver.LastContext;
            Assert.That(oldContext.End(), Is.True);
            core.Tick(0.25f);
            Assert.That(receiver.Activations, Is.EqualTo(2));
            Assert.That(oldContext.Cancel(), Is.False);
            Assert.That(receiver.LastContext.IsActive, Is.True);
        }

        [Test]
        public void FailedEventDropsQueuedWorkAndDoesNotPoisonNextDispatch()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag first = registry.Register("Event.First");
            GameplayTag second = registry.Register("Event.Second");
            using var core = new AbilitySystemCore(registry);
            var receiver = new RecordingAbility();
            core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { second }), receiver);
            core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { first }),
                new RecordingAbility
                {
                    OnActivate = context =>
                    {
                        context.System.SendGameplayEvent(new GameplayEventData(second));
                        throw new InvalidOperationException("activation failed");
                    }
                });

            Assert.Throws<InvalidOperationException>(() => core.SendGameplayEvent(new GameplayEventData(first)));
            Assert.That(receiver.Activations, Is.Zero);
            core.SendGameplayEvent(new GameplayEventData(second));
            Assert.That(receiver.Activations, Is.EqualTo(1));
        }

        [Test]
        public void EffectDiagnosticsAndBreakdownTrackStacksSuspensionAndRemoval()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag requirement = registry.Register("State.Required");
            using var source = new AbilitySystemCore(registry);
            using var core = MakeSystem(registry, 10f);
            core.Tags.AddTag(requirement);
            var stacking = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                new[] { Mod(AttributeModifierOp.AddBase, 3f), Mod(AttributeModifierOp.Multiply, 2f) },
                duration: 4f, stackingPolicy: GameplayEffectStackingPolicy.AggregateByTarget, maxStacks: 2,
                ongoingRequiredTags: new[] { requirement });
            core.TryApplyEffect(stacking, out var handle, source);
            core.TryApplyEffect(stacking, out _, core);
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(AttributeModifierOp.AddFinal, 2f) }), out _);
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(AttributeModifierOp.AddBase, -1f) }, period: 1f), out _);

            var effects = new List<ActiveEffectDiagnostic>();
            var contributions = new List<AttributeModifierContribution>();
            core.Tick(1f);
            core.FillActiveEffectSnapshots(effects);
            ActiveEffectDiagnostic original = effects[0];
            Assert.That(effects.Count, Is.EqualTo(3));
            Assert.That(original.Handle, Is.EqualTo(handle));
            Assert.That(original.Definition, Is.SameAs(stacking));
            Assert.That(original.Instigator, Is.SameAs(source));
            Assert.That(original.TotalDuration, Is.EqualTo(4f));
            Assert.That(original.RemainingDuration, Is.EqualTo(3f));
            Assert.That(original.StackCount, Is.EqualTo(2));
            Assert.That(effects[1].TotalDuration, Is.EqualTo(float.PositiveInfinity));

            AttributeValue value = core.FillAttributeModifierBreakdown(Resource, contributions);
            Assert.That(value.BaseValue, Is.EqualTo(9f));
            Assert.That(contributions.Count, Is.EqualTo(3));
            Assert.That(contributions[0].EffectHandle, Is.EqualTo(handle));
            Assert.That(contributions[0].Definition, Is.SameAs(stacking));
            Assert.That(contributions[0].Operation, Is.EqualTo(AttributeModifierOp.AddBase));
            Assert.That(contributions[0].MagnitudePerStack, Is.EqualTo(3f));
            Assert.That(contributions[0].StackedMagnitude, Is.EqualTo(6f));
            Assert.That(contributions[1].StackedMagnitude, Is.EqualTo(4f));
            Assert.That(value.CurrentValue, Is.EqualTo(Replay(value, contributions)));

            core.Tags.RemoveTag(requirement);
            core.FillActiveEffectSnapshots(effects);
            Assert.That(effects[0].IsSuspended, Is.True);
            Assert.That(original.IsSuspended, Is.False);
            Assert.That(core.FillAttributeModifierBreakdown(Resource, contributions).CurrentValue, Is.EqualTo(11f));
            Assert.That(contributions.Count, Is.EqualTo(1));
            core.Tags.AddTag(requirement);
            Assert.That(core.FillAttributeModifierBreakdown(Resource, contributions).CurrentValue, Is.EqualTo(62f));
            core.RemoveEffect(handle);
            core.FillActiveEffectSnapshots(effects);
            Assert.That(effects.Count, Is.EqualTo(2));
            Assert.That(core.FillAttributeModifierBreakdown(Resource, contributions).CurrentValue, Is.EqualTo(11f));
            Assert.That(contributions.Count, Is.EqualTo(1));
        }

        [Test]
        public void AbilityDiagnosisReportsConcurrentBlocksAndLongestCooldown()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag required = registry.Register("State.Ready");
            GameplayTag blocked = registry.Register("State.Blocked");
            GameplayTag blockedChild = registry.Register("State.Blocked.Move");
            GameplayTag stunned = registry.Register("State.Stunned");
            GameplayTag cooldown = registry.Register("Cooldown.Ability");
            GameplayTag cooldownChild = registry.Register("Cooldown.Ability.Shared");
            using var core = MakeSystem(registry, 2f);
            var ability = new RecordingAbility { EndImmediately = false };
            GameplayAbilitySpecHandle handle = core.GrantAbility(new GameplayAbilityDefinition(
                cooldownTag: cooldown,
                cooldownEffect: new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                    duration: 2f, grantedTags: new[] { cooldown }),
                costEffect: new GameplayEffectDefinition(modifiers: new[] { Mod(AttributeModifierOp.AddBase, -2f) }),
                activationRequiredTags: new[] { required },
                activationBlockedTags: new[] { blocked, stunned }), ability);
            var tags = new List<GameplayTag>();

            Assert.That(core.DiagnoseAbilityActivation(handle, tags, out var diagnosis), Is.True);
            Assert.That(diagnosis.IsMissingRequiredTags, Is.True);
            Assert.That(diagnosis.CanActivateEvaluated, Is.False);
            core.Tags.AddTag(required);
            ability.Allowed = false;
            core.DiagnoseAbilityActivation(handle, tags, out diagnosis);
            Assert.That(diagnosis.CanActivateEvaluated, Is.True);
            Assert.That(diagnosis.IsRejectedByCanActivate, Is.True);
            ability.Allowed = true;
            core.DiagnoseAbilityActivation(handle, tags, out diagnosis);
            Assert.That(diagnosis.IsReady, Is.True);
            Assert.That(core.Attributes.Get(Resource).BaseValue, Is.EqualTo(2f));
            Assert.That(core.TryActivateAbility(handle), Is.True);
            core.DiagnoseAbilityActivation(handle, tags, out diagnosis);
            Assert.That(diagnosis.IsActive, Is.True);
            Assert.That(diagnosis.RemainingCooldown, Is.EqualTo(2f));

            core.EndAbility(handle);
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                duration: 4f, grantedTags: new[] { cooldownChild }), out _);
            core.Tags.AddTag(blockedChild);
            core.Tags.AddTag(stunned);
            core.Tick(1f);
            core.DiagnoseAbilityActivation(handle, tags, out diagnosis);
            Assert.That(diagnosis.IsActive, Is.False);
            Assert.That(diagnosis.IsOnCooldown, Is.True);
            Assert.That(diagnosis.RemainingCooldown, Is.EqualTo(3f));
            Assert.That(diagnosis.IsBlockedByTags, Is.True);
            Assert.That(tags, Is.EqualTo(new[] { blocked, stunned }));
            core.Tags.RemoveTag(blockedChild);
            core.Tags.RemoveTag(stunned);
            core.Tick(3f);
            core.DiagnoseAbilityActivation(handle, tags, out diagnosis);
            Assert.That(diagnosis.IsOnCooldown, Is.False);
            Assert.That(diagnosis.IsCostBlocked, Is.True);
            Assert.That(diagnosis.IsReady, Is.False);
            Assert.That(tags, Is.Empty);

            core.Tags.AddTag(cooldown);
            core.DiagnoseAbilityActivation(handle, tags, out diagnosis);
            Assert.That(diagnosis.IsOnCooldown, Is.True);
            Assert.That(diagnosis.RemainingCooldown, Is.Zero);
            Assert.That(core.DiagnoseAbilityActivation(default, tags, out diagnosis), Is.False);
            Assert.That(diagnosis.IsReady, Is.False);
        }

        [Test]
        public void BaseOverridesComposeWithAttachmentsWhileFinalOverridesTakePrecedence()
        {
            using var core = MakeSystem(new GameplayTagRegistry(), 10f);
            var weapon = new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(AttributeModifierOp.OverrideBase, 20f) });
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(AttributeModifierOp.AddFinal, 3f), Mod(AttributeModifierOp.Multiply, 2f),
                    Mod(AttributeModifierOp.AddBase, 5f) }), out _);
            core.TryApplyEffect(weapon, out var first);
            core.TryApplyEffect(weapon, out var second);
            Assert.That(first, Is.Not.EqualTo(second));
            Assert.That(core.Attributes.Get(Resource).CurrentValue, Is.EqualTo(53f));
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(AttributeModifierOp.OverrideBase, 40f), Mod(AttributeModifierOp.Override, 1f),
                    Mod(AttributeModifierOp.Override, 7f) }), out var forced);
            Assert.That(core.Attributes.Get(Resource).CurrentValue, Is.EqualTo(7f));
            core.RemoveEffect(forced);
            core.RemoveEffect(second);
            Assert.That(core.Attributes.Get(Resource).CurrentValue, Is.EqualTo(53f));
            core.RemoveEffect(first);
            Assert.That(core.Attributes.Get(Resource).CurrentValue, Is.EqualTo(33f));
            Assert.That(core.Attributes.Get(Resource).BaseValue, Is.EqualTo(10f));
        }

        [TestCase(true, 4f)]
        [TestCase(false, 2.5f)]
        public void StackRefreshAtCapPreservesPeriodProgress(bool refresh, float expectedDuration)
        {
            using var core = MakeSystem(new GameplayTagRegistry(), 10f);
            var effect = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                new[] { Mod(AttributeModifierOp.AddBase, -1f) }, duration: 4f, period: 2f,
                stackingPolicy: GameplayEffectStackingPolicy.AggregateByTarget, maxStacks: 1,
                refreshDurationOnStack: refresh);
            core.TryApplyEffect(effect, out var first);
            core.Tick(1.5f);
            core.TryApplyEffect(effect, out var second);
            Assert.That(second, Is.EqualTo(first));
            core.TryGetEffect(first, out var active);
            Assert.That(active.StackCount, Is.EqualTo(1));
            Assert.That(active.RemainingDuration, Is.EqualTo(expectedDuration));
            Assert.That(active.TimeUntilPeriod, Is.EqualTo(0.5f));
            core.Tick(0.5f);
            Assert.That(core.Attributes.Get(Resource).BaseValue, Is.EqualTo(9f));
        }

        [Test]
        public void WarmedDiagnosticsEventDispatchAndTickAllocateNoManagedMemory()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag tag = registry.Register("Event.Trigger");
            GameplayTag followup = registry.Register("Event.Followup");
            GameplayTag blocked = registry.Register("State.Blocked");
            GameplayTag cancelled = registry.Register("Ability.Cancelled");
            GameplayTag cue = registry.Register("Cue.Cost");
            using var core = MakeSystem(registry, 10f);
            core.Tags.AddTag(blocked);
            core.CueTriggered += _ => { };
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(AttributeModifierOp.AddFinal, 1f) }), out _);
            core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                new[] { Mod(AttributeModifierOp.AddBase, 0f) }, period: 0.25f), out _);
            var eventData = new GameplayEventData(tag);
            var followupData = new GameplayEventData(followup);
            var ability = new RecordingAbility { OnActivate = context => context.System.SendGameplayEvent(followupData) };
            var followupAbility = new RecordingAbility();
            var transitioningAbility = new RecordingAbility { EndImmediately = false };
            GameplayAbilitySpecHandle transitioningHandle = core.GrantAbility(
                new GameplayAbilityDefinition(abilityTags: new[] { cancelled }), transitioningAbility);
            GameplayAbilitySpecHandle readyHandle = core.GrantAbility(new GameplayAbilityDefinition(
                triggerEventTags: new[] { tag }, cancelAbilitiesWithTags: new[] { cancelled },
                costEffect: new GameplayEffectDefinition(modifiers: new[] { Mod(AttributeModifierOp.AddBase, 0f) },
                    cueTags: new[] { cue })), ability);
            core.GrantAbility(new GameplayAbilityDefinition(triggerEventTags: new[] { followup }), followupAbility);
            GameplayAbilitySpecHandle blockedHandle = core.GrantAbility(new GameplayAbilityDefinition(
                triggerEventTags: new[] { tag }, activationBlockedTags: new[] { blocked }), new RecordingAbility());
            var effects = new List<ActiveEffectDiagnostic>(2);
            var contributions = new List<AttributeModifierContribution>(1);
            var tags = new List<GameplayTag>(1);

            void Step()
            {
                core.TryActivateAbility(transitioningHandle);
                core.FillActiveEffectSnapshots(effects);
                core.FillAttributeModifierBreakdown(Resource, contributions);
                core.DiagnoseAbilityActivation(readyHandle, tags, out _);
                core.DiagnoseAbilityActivation(blockedHandle, tags, out _);
                core.SendGameplayEvent(eventData);
                core.Tick(0.25f);
            }

            Step();
            Assert.That(Step, Is.Not.AllocatingGCMemory());
            Assert.That(ability.Activations, Is.GreaterThanOrEqualTo(2));
            Assert.That(followupAbility.Activations, Is.EqualTo(ability.Activations));
            Assert.That(transitioningAbility.LastContext.IsActive, Is.False);
        }

        private static AbilitySystemCore MakeSystem(GameplayTagRegistry registry, float baseValue)
        {
            var attributes = new AttributeSet();
            attributes.Register(Resource, baseValue);
            return new AbilitySystemCore(registry, attributes);
        }

        private static AttributeModifier Mod(AttributeModifierOp operation, float magnitude) =>
            new AttributeModifier(Resource, operation, magnitude);

        private static float Replay(AttributeValue value, List<AttributeModifierContribution> contributions)
        {
            var modifiers = new List<AttributeModifier>();
            foreach (AttributeModifierContribution contribution in contributions)
                for (int stack = 0; stack < contribution.StackCount; stack++) modifiers.Add(contribution.Modifier);
            return new FloatAttributeAggregator().Aggregate(value.BaseValue, modifiers);
        }

        private sealed class RecordingAbility : IGameplayAbility
        {
            public bool Allowed = true;
            public bool EndImmediately = true;
            public int Activations;
            public int Ticks;
            public GameplayAbilityContext CheckedContext;
            public GameplayAbilityContext LastContext;
            public Action<GameplayAbilityContext> OnActivate;
            public Action<GameplayAbilityContext> OnTick;

            public bool CanActivate(GameplayAbilityContext context)
            {
                CheckedContext = context;
                return Allowed;
            }

            public void Activate(GameplayAbilityContext context)
            {
                Activations++;
                LastContext = context;
                OnActivate?.Invoke(context);
                if (EndImmediately) context.End();
            }

            public void Tick(GameplayAbilityContext context, float fixedDeltaTime)
            {
                Ticks++;
                OnTick?.Invoke(context);
            }

            public void Cancel(GameplayAbilityContext context) { }
            public void End(GameplayAbilityContext context) { }
        }
    }
}
