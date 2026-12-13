using System;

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
            ValidateTags(definition.TriggerEventTags);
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
            if (spec.IsStarting) throw new InvalidOperationException("技能正在提交激活状态。");
            _abilities.Remove(spec);
            _abilityIndex.Remove(handle);
            FinishAbility(spec.Context, true);
            return true;
        }

        public bool TryActivateAbility(GameplayAbilitySpecHandle handle) => TryActivateAbility(handle, default);

        /// <summary>向当前宿主发送玩法事件。重入事件按入队顺序在当前更新完成后处理。</summary>
        public void SendGameplayEvent(in GameplayEventData eventData)
        {
            EnsureRunning();
            _tags.Registry.Validate(eventData.EventTag);
            _pendingGameplayEvents.Enqueue(eventData);
            DispatchPending();
        }

        private void DispatchGameplayEvent(in GameplayEventData eventData)
        {
            try
            {
                foreach (GameplayAbilitySpec spec in _abilities)
                {
                    foreach (GameplayTag trigger in spec.Definition.TriggerEventTags)
                    {
                        if (!_tags.Registry.MatchesTag(eventData.EventTag, trigger)) continue;
                        _eventAbilities.Add(spec.Handle);
                        break;
                    }
                }

                foreach (GameplayAbilitySpecHandle handle in _eventAbilities)
                    TryActivateAbility(handle, in eventData);
            }
            finally { _eventAbilities.Clear(); }
        }

        private bool TryActivateAbility(GameplayAbilitySpecHandle handle, in GameplayEventData triggerEvent)
        {
            EnsureRunning();
            if (!TryGetAbility(handle, out GameplayAbilitySpec spec) || spec.IsActive || spec.IsEnding) return false;
            GameplayAbilityDefinition definition = spec.Definition;
            if (IsOnCooldown(definition) ||
                !HasAll(definition.ActivationRequiredTags) || HasAny(definition.ActivationBlockedTags) ||
                IsBlockedByActiveAbility(definition))
                return false;

            using var mutation = BeginMutation();
            var context = new GameplayAbilityContext(this, spec, checked(++_lastActivationId), in triggerEvent);
            if (!spec.Ability.CanActivate(context)) return false;
            GameplayEffectDefinition cooldown = definition.CooldownEffect;
            GameplayEffectDefinition cost = definition.CostEffect;
            if (!MeetsCooldownRequirements(definition) || !PrepareAbilityCost(definition)) return false;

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
            if (!context.IsActive) return false;
            using var mutation = BeginMutation();
            GameplayAbilitySpec spec = context.Spec;
            if (spec.IsStarting) throw new InvalidOperationException("技能正在提交激活状态。");
            spec.IsEnding = true;
            spec.Context = default;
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
            int start = _abilityCancellations.Count;
            try
            {
                foreach (GameplayAbilitySpec spec in _abilities)
                    if (spec != activating && spec.IsActive && MatchesAny(spec.Definition.AbilityTags, filters))
                        _abilityCancellations.Add(spec.Context);
                int end = _abilityCancellations.Count;
                for (int i = start; i < end; i++) FinishAbility(_abilityCancellations[i], true);
            }
            finally { _abilityCancellations.RemoveRange(start, _abilityCancellations.Count - start); }
        }

        private bool IsBlockedByActiveAbility(GameplayAbilityDefinition definition)
        {
            foreach (GameplayAbilitySpec active in _abilities)
                if (active.IsActive && MatchesAny(definition.AbilityTags, active.Definition.BlockAbilitiesWithTags))
                    return true;
            return false;
        }

        private bool IsOnCooldown(GameplayAbilityDefinition definition) =>
            definition.CooldownTag.IsValid && _tags.HasTag(definition.CooldownTag);

        private bool MeetsCooldownRequirements(GameplayAbilityDefinition definition) =>
            definition.CooldownEffect == null || MeetsApplicationRequirements(definition.CooldownEffect);

        private bool PrepareAbilityCost(GameplayAbilityDefinition definition) =>
            definition.CostEffect == null ||
            (MeetsApplicationRequirements(definition.CostEffect) && PrepareExecution(definition.CostEffect, this, 1, true));
    }
}
