using System;
using System.Collections;
using System.Collections.Generic;
using LiteFramework.Core.Clock;
using LiteFramework.Gameplay.Gas.Core;
using LiteFramework.Gameplay.Gas.Unity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace LiteFramework.Gameplay.Gas.Tests
{
    /// <summary>验证 Unity 宿主的固定步进、诊断快照及路由回收。</summary>
    public sealed class GasHostTests
    {
        [UnityTest]
        public IEnumerator HostTicksClockAndDisposesCoreOnDestroy()
        {
            var owner = new GameObject(nameof(AbilitySystemHost));
            try
            {
                var registry = new GameplayTagRegistry();
                GameplayTag buff = registry.Register("State.Buff");
                GameplayTag cue = registry.Register("Cue.Buff");
                var health = new AttributeId("Health");
                var attributes = new AttributeSet();
                attributes.Register(health, 10);
                float step = Time.fixedDeltaTime;
                var clock = new FixedStepClock(step, Mathf.Max(step, 0.25f));
                AbilitySystemHost host = owner.AddComponent<AbilitySystemHost>();
                host.Initialize(registry, attributes, actorId: 3, clock: clock);
                AbilitySystemCore core = host.Core;
                var events = new List<GameplayCueEventType>();
                using var router = new GameplayCueRouter(core);
                router.Register(cue, item => events.Add(item.EventType));
                core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                    new[] { new AttributeModifier(health, AttributeModifierOp.AddBase, 5) },
                    duration: step, grantedTags: new[] { buff }, cueTags: new[] { cue }), out _);
                GasDebugSnapshot snapshot = host.CaptureSnapshot();
                Assert.That(snapshot.Tags[buff], Is.EqualTo(1));
                Assert.That(snapshot.Attributes[health].CurrentValue, Is.EqualTo(15));
                Assert.That(snapshot.ActiveEffects[0].StackCount, Is.EqualTo(1));

                yield return new WaitForFixedUpdate();
                Assert.That(clock.TotalSteps, Is.GreaterThanOrEqualTo(1));
                Assert.That(host.CaptureSnapshot().ActiveEffects, Is.Empty);
                Assert.That(snapshot.ActiveEffects[0].RemainingDuration, Is.EqualTo(step));
                Assert.That(snapshot.Attributes[health].CurrentValue, Is.EqualTo(15));
                Assert.That(events, Is.EqualTo(new[] { GameplayCueEventType.OnActive, GameplayCueEventType.Removed }));

                core.TryApplyEffect(new GameplayEffectDefinition(GameplayEffectDurationPolicy.Infinite,
                    cueTags: new[] { cue }), out _);
                UnityEngine.Object.Destroy(owner);
                yield return null;
                Assert.Throws<ObjectDisposedException>(() => core.Tick(step));
                Assert.That(events[3], Is.EqualTo(GameplayCueEventType.Removed));
            }
            finally
            {
                if (owner != null) UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void CueRouterUsesTheNearestRegisteredParentAndExactRoutesOverrideIt()
        {
            var registry = new GameplayTagRegistry();
            GameplayTag root = registry.Register("Cue");
            GameplayTag parent = registry.Register("Cue.Hit");
            GameplayTag child = registry.Register("Cue.Hit.Fire");
            using var system = new AbilitySystemCore(registry);
            using var router = new GameplayCueRouter(system);
            var calls = new List<GameplayTag>();
            Action<GameplayCueEvent> exact = item => calls.Add(item.CueTag);
            router.Register(root, _ => calls.Add(root));
            router.Register(parent, _ => calls.Add(parent));
            var hit = new GameplayEffectDefinition(cueTags: new[] { child });
            system.TryApplyEffect(hit, out _);
            router.Register(child, exact);
            system.TryApplyEffect(hit, out _);
            router.Unregister(child, exact);
            system.TryApplyEffect(hit, out _);
            router.Dispose();
            system.TryApplyEffect(hit, out _);
            Assert.That(calls, Is.EqualTo(new[] { parent, child, parent }));
        }
    }
}
