using System;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>配置技能消耗、冷却和激活期间的标签关系。</summary>
    public sealed class GameplayAbilityDefinition
    {
        private readonly GameplayTag[] _abilityTags;
        private readonly GameplayTag[] _activationRequiredTags;
        private readonly GameplayTag[] _activationBlockedTags;
        private readonly GameplayTag[] _activationOwnedTags;
        private readonly GameplayTag[] _blockAbilitiesWithTags;
        private readonly GameplayTag[] _cancelAbilitiesWithTags;
        private readonly GameplayTag[] _triggerEventTags;

        public GameplayAbilityDefinition(GameplayTag[] abilityTags = null, GameplayEffectDefinition costEffect = null,
            GameplayTag cooldownTag = default, GameplayEffectDefinition cooldownEffect = null,
            GameplayTag[] activationRequiredTags = null, GameplayTag[] activationBlockedTags = null,
            GameplayTag[] activationOwnedTags = null, GameplayTag[] blockAbilitiesWithTags = null,
            GameplayTag[] cancelAbilitiesWithTags = null, GameplayTag[] triggerEventTags = null)
        {
            if (costEffect != null && costEffect.DurationPolicy != GameplayEffectDurationPolicy.Instant)
                throw new ArgumentException("技能消耗必须使用瞬时效果。", nameof(costEffect));
            if (cooldownEffect != null)
            {
                if (!cooldownTag.IsValid || cooldownEffect.DurationPolicy != GameplayEffectDurationPolicy.HasDuration)
                    throw new ArgumentException("技能冷却需要冷却标签和限时效果。", nameof(cooldownEffect));
                bool grantsCooldown = false;
                foreach (GameplayTag tag in cooldownEffect.GrantedTags)
                    grantsCooldown |= cooldownTag.Registry.MatchesTag(tag, cooldownTag);
                if (!grantsCooldown)
                    throw new ArgumentException("冷却效果必须授予冷却标签。", nameof(cooldownEffect));
            }

            CostEffect = costEffect;
            CooldownTag = cooldownTag;
            CooldownEffect = cooldownEffect;
            _abilityTags = GasValidation.CopyTags(abilityTags);
            _activationRequiredTags = GasValidation.CopyTags(activationRequiredTags);
            _activationBlockedTags = GasValidation.CopyTags(activationBlockedTags);
            _activationOwnedTags = GasValidation.CopyTags(activationOwnedTags);
            _blockAbilitiesWithTags = GasValidation.CopyTags(blockAbilitiesWithTags);
            _cancelAbilitiesWithTags = GasValidation.CopyTags(cancelAbilitiesWithTags);
            _triggerEventTags = GasValidation.CopyTags(triggerEventTags);
        }

        public GameplayEffectDefinition CostEffect { get; }
        public GameplayTag CooldownTag { get; }
        public GameplayEffectDefinition CooldownEffect { get; }
        public ReadOnlySpan<GameplayTag> AbilityTags => _abilityTags;
        public ReadOnlySpan<GameplayTag> ActivationRequiredTags => _activationRequiredTags;
        public ReadOnlySpan<GameplayTag> ActivationBlockedTags => _activationBlockedTags;
        public ReadOnlySpan<GameplayTag> ActivationOwnedTags => _activationOwnedTags;
        public ReadOnlySpan<GameplayTag> BlockAbilitiesWithTags => _blockAbilitiesWithTags;
        public ReadOnlySpan<GameplayTag> CancelAbilitiesWithTags => _cancelAbilitiesWithTags;
        public ReadOnlySpan<GameplayTag> TriggerEventTags => _triggerEventTags;
    }
}
