using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using LiteFramework.Gameplay.Gas.Core;

namespace LiteFramework.Gameplay.Gas.Unity
{
    /// <summary>复制某一时点的标签计数、属性、生效效果和激活技能。</summary>
    public sealed class GasDebugSnapshot
    {
        public GasDebugSnapshot(AbilitySystemCore system)
        {
            if (system == null) throw new ArgumentNullException(nameof(system));
            var tags = new Dictionary<GameplayTag, int>();
            foreach (KeyValuePair<GameplayTag, int> entry in system.Tags.ExplicitCounts) tags.Add(entry.Key, entry.Value);
            Tags = new ReadOnlyDictionary<GameplayTag, int>(tags);

            var attributes = new Dictionary<AttributeId, AttributeValue>();
            foreach (KeyValuePair<AttributeId, AttributeValue> entry in system.Attributes.Values)
                attributes.Add(entry.Key, entry.Value);
            Attributes = new ReadOnlyDictionary<AttributeId, AttributeValue>(attributes);

            var effects = new List<GasEffectSnapshot>();
            foreach (ActiveGameplayEffect effect in system.ActiveEffects) effects.Add(new GasEffectSnapshot(effect));
            ActiveEffects = effects.AsReadOnly();

            var abilities = new List<GameplayAbilitySpecHandle>();
            foreach (GameplayAbilitySpec spec in system.GrantedAbilities)
                if (spec.IsActive) abilities.Add(spec.Handle);
            ActiveAbilities = abilities.AsReadOnly();
        }

        public IReadOnlyDictionary<GameplayTag, int> Tags { get; }
        public IReadOnlyDictionary<AttributeId, AttributeValue> Attributes { get; }
        public IReadOnlyList<GasEffectSnapshot> ActiveEffects { get; }
        public IReadOnlyList<GameplayAbilitySpecHandle> ActiveAbilities { get; }
    }

    /// <summary>记录生效效果的剩余时间、叠层和挂起状态。</summary>
    public readonly struct GasEffectSnapshot
    {
        internal GasEffectSnapshot(ActiveGameplayEffect effect)
        {
            Handle = effect.Handle;
            RemainingDuration = effect.RemainingDuration;
            StackCount = effect.StackCount;
            IsSuspended = effect.IsSuspended;
        }

        public ActiveGameplayEffectHandle Handle { get; }
        public float RemainingDuration { get; }
        public int StackCount { get; }
        public bool IsSuspended { get; }
    }
}
