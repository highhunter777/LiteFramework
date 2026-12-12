using System;
using System.Collections.Generic;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>管理技能授予和激活生命周期。</summary>
    public sealed partial class AbilitySystemCore
    {
        public GameplayAbilitySpecHandle GrantAbility(GameplayAbilityDefinition definition, IGameplayAbility ability)
        {
            EnsureRunning();
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (ability == null) throw new ArgumentNullException(nameof(ability));
            ValidateTags(definition.AbilityTags);
            ValidateTags(definition.ActivationRequiredTags);
            ValidateTags(definition.ActivationBlockedTags);
            ValidateTags(definition.ActivationOwnedTags);
            ValidateTags(definition.BlockAbilitiesWithTags);
            ValidateTags(definition.CancelAbilitiesWithTags);
            if (definition.CooldownTag.IsValid) _tags.Registry.Validate(definition.CooldownTag);
            if (definition.CostEffect != null) ValidateEffect(definition.CostEffect);
            if (definition.CooldownEffect != null) ValidateEffect(definition.CooldownEffect);

            var handle = new GameplayAbilitySpecHandle(this, checked(++_lastAbilityId));
            var spec = new GameplayAbilitySpec(handle, definition, ability);
            _abilities.Add(spec);
            _abilityIndex.Add(handle, spec);
            return handle;
        }

        public bool TryGetAbility(GameplayAbilitySpecHandle handle, out GameplayAbilitySpec spec)
        {
            EnsureOpen();
            return _abilityIndex.TryGetValue(handle, out spec);
        }

        public bool RevokeAbility(GameplayAbilitySpecHandle handle)
        {
            if (!TryGetAbility(handle, out GameplayAbilitySpec spec)) return false;
            _abilities.Remove(spec);
            _abilityIndex.Remove(handle);
            FinishAbility(spec.Context, true);
            return true;
        }

        public bool TryActivateAbility(GameplayAbilitySpecHandle handle)
        {
            EnsureRunning();
            if (!TryGetAbility(handle, out GameplayAbilitySpec spec) || spec.IsActive || spec.IsEnding) return false;
            GameplayAbilityDefinition definition = spec.Definition;
            if ((definition.CooldownTag.IsValid && _tags.HasTag(definition.CooldownTag)) ||
                !HasAll(definition.ActivationRequiredTags) || HasAny(definition.ActivationBlockedTags))
                return false;

            foreach (GameplayAbilitySpec active in _abilities)
                if (active.IsActive && MatchesAny(definition.AbilityTags, active.Definition.BlockAbilitiesWithTags))
                    return false;

            var context = new GameplayAbilityContext(this, spec);
            if (!spec.Ability.CanActivate(context)) return false;
            GameplayEffectDefinition cooldown = definition.CooldownEffect;
            GameplayEffectDefinition cost = definition.CostEffect;
            if (cooldown != null && !MeetsApplicationRequirements(cooldown)) return false;
            if (cost != null && (!MeetsApplicationRequirements(cost) || !PrepareExecution(cost, this, 1, true))) return false;

            using var mutation = BeginMutation();
            spec.Context = context;
            spec.IsStarting = true;
            try
            {
                if (cost != null) CommitInstant(cost, ActorId);
                if (cooldown != null) ApplyPersistent(cooldown, this);
                spec.OwnsTags = true;
                ChangeOwnedTags(definition.ActivationOwnedTags, true);
                spec.IsStarting = false;
                CancelMatching(spec, definition.CancelAbilitiesWithTags);
                if (context.IsActive) spec.Ability.Activate(context);
                return true;
            }
            catch
            {
                spec.IsStarting = false;
                FinishAbility(context, true);
                throw;
            }
        }

        public bool EndAbility(GameplayAbilitySpecHandle handle) =>
            TryGetAbility(handle, out GameplayAbilitySpec spec) && FinishAbility(spec.Context, false);

        public bool CancelAbility(GameplayAbilitySpecHandle handle) =>
            TryGetAbility(handle, out GameplayAbilitySpec spec) && FinishAbility(spec.Context, true);

        internal bool FinishAbility(GameplayAbilityContext context, bool cancelled)
        {
            EnsureOpen();
            if (context == null || !context.IsActive) return false;
            using var mutation = BeginMutation();
            GameplayAbilitySpec spec = context.Spec;
            if (spec.IsStarting) throw new InvalidOperationException("技能正在提交激活状态。");
            spec.IsEnding = true;
            spec.Context = null;
            try
            {
                if (spec.OwnsTags)
                {
                    spec.OwnsTags = false;
                    ChangeOwnedTags(spec.Definition.ActivationOwnedTags, false);
                }
                try
                {
                    if (cancelled) spec.Ability.Cancel(context);
                }
                finally { spec.Ability.End(context); }
            }
            finally { spec.IsEnding = false; }
            return true;
        }

        private void CancelMatching(GameplayAbilitySpec activating, ReadOnlySpan<GameplayTag> filters)
        {
            if (filters.IsEmpty) return;
            var cancellations = new List<GameplayAbilityContext>();
            foreach (GameplayAbilitySpec spec in _abilities)
                if (spec != activating && spec.IsActive && MatchesAny(spec.Definition.AbilityTags, filters))
                    cancellations.Add(spec.Context);
            foreach (GameplayAbilityContext context in cancellations) FinishAbility(context, true);
        }
    }
}
