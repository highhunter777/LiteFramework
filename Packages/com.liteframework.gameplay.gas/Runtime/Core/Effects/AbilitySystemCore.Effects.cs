using System;
using System.Collections.Generic;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>管理效果的施加、叠层、计时和移除。</summary>
    public sealed partial class AbilitySystemCore
    {
        private readonly List<ActiveGameplayEffect> _dispelMatches = new();

        /// <summary>检查瞬时消耗是否满足施加条件以及扣除后的非负约束。</summary>
        public bool CanAfford(GameplayEffectDefinition costEffect)
        {
            EnsureOpen();
            if (costEffect == null) throw new ArgumentNullException(nameof(costEffect));
            if (costEffect.DurationPolicy != GameplayEffectDurationPolicy.Instant)
                throw new ArgumentException("消耗必须使用瞬时效果。", nameof(costEffect));
            ValidateEffect(costEffect);
            return MeetsApplicationRequirements(costEffect) && PrepareExecution(costEffect, this, 1, true);
        }

        /// <summary>施加效果，瞬时效果成功时返回无效的持续句柄。</summary>
        public bool TryApplyEffect(GameplayEffectDefinition definition, out ActiveGameplayEffectHandle handle,
            AbilitySystemCore source = null)
        {
            return TryApplyEffect(definition, out handle, source, 0f, 0);
        }

        /// <summary>施加效果并为执行公式携带无分配的数值和整数上下文。</summary>
        public bool TryApplyEffect(GameplayEffectDefinition definition, out ActiveGameplayEffectHandle handle,
            AbilitySystemCore source, float magnitude, int contextId)
        {
            EnsureRunning();
            GasValidation.Finite(magnitude, nameof(magnitude));
            source ??= this;
            source.EnsureRunning();
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            ValidateEffect(definition);
            handle = default;
            if (!MeetsApplicationRequirements(definition)) return false;

            using var mutation = BeginMutation();
            if (definition.DurationPolicy == GameplayEffectDurationPolicy.Instant)
            {
                PrepareExecution(definition, source, 1, false, magnitude, contextId);
                CommitInstant(definition, source.ActorId);
                return true;
            }

            handle = ApplyPersistent(definition, source);
            return true;
        }

        public bool TryGetEffect(ActiveGameplayEffectHandle handle, out ActiveGameplayEffect effect)
        {
            EnsureOpen();
            if (handle.Owner == this && _effectIndex.TryGetValue(handle.Id, out effect) && effect.Handle == handle)
                return true;
            effect = null;
            return false;
        }

        public bool RemoveEffect(ActiveGameplayEffectHandle handle)
        {
            if (!TryGetEffect(handle, out ActiveGameplayEffect effect)) return false;
            using var mutation = BeginMutation();
            RemoveEffect(effect);
            return true;
        }

        private void CommitInstant(GameplayEffectDefinition definition, int sourceId)
        {
            _attributes.Commit(_attributeChanges);
            Dispel(definition.RemoveEffectsWithTags);
            Emit(definition, GameplayCueEventType.Executed, sourceId, default);
        }

        private ActiveGameplayEffectHandle ApplyPersistent(GameplayEffectDefinition definition, AbilitySystemCore source)
        {
            Dispel(definition.RemoveEffectsWithTags);
            if (definition.StackingPolicy != GameplayEffectStackingPolicy.None)
            {
                foreach (ActiveGameplayEffect existing in _effects)
                {
                    if (existing.Definition != definition ||
                        (definition.StackingPolicy == GameplayEffectStackingPolicy.AggregateBySource && existing.Source != source))
                        continue;
                    if (existing.StackCount < definition.MaxStacks) existing.StackCount++;
                    if (definition.RefreshDurationOnStack && definition.DurationPolicy == GameplayEffectDurationPolicy.HasDuration)
                        existing.DurationRemaining = definition.Duration;
                    RefreshPersistentEffects();
                    return existing.Handle;
                }
            }

            int id = _freeEffectIds.Count > 0 ? _freeEffectIds.Pop() : checked(++_lastEffectId);
            var handle = new ActiveGameplayEffectHandle(this, id, checked(++_lastEffectGeneration));
            var effect = new ActiveGameplayEffect(handle, definition, source);
            _effects.Add(effect);
            _effectIndex.Add(id, effect);
            Emit(definition, GameplayCueEventType.OnActive, source.ActorId, handle);
            ChangeOwnedTags(definition.GrantedTags, true);
            return handle;
        }

        private void RemoveEffect(ActiveGameplayEffect effect)
        {
            _effectIndex.Remove(effect.Handle.Id);
            _effects.Remove(effect);
            _freeEffectIds.Push(effect.Handle.Id);
            Emit(effect.Definition, GameplayCueEventType.Removed, effect.SourceId, effect.Handle);
            ChangeOwnedTags(effect.Definition.GrantedTags, false);
        }

        private void ChangeOwnedTags(ReadOnlySpan<GameplayTag> tags, bool add)
        {
            _tags.ChangeTags(tags, add, _refreshPersistentEffects);
        }

        private void Dispel(ReadOnlySpan<GameplayTag> filters)
        {
            if (filters.IsEmpty) return;
            int start = _dispelMatches.Count;
            try
            {
                foreach (ActiveGameplayEffect effect in _effects)
                    if (MatchesAny(effect.Definition.EffectTags, filters) || MatchesAny(effect.Definition.GrantedTags, filters))
                        _dispelMatches.Add(effect);
                int end = _dispelMatches.Count;
                for (int i = start; i < end; i++)
                {
                    ActiveGameplayEffect effect = _dispelMatches[i];
                    if (TryGetEffect(effect.Handle, out _)) RemoveEffect(effect);
                }
            }
            finally { _dispelMatches.RemoveRange(start, _dispelMatches.Count - start); }
        }

        private void StepEffect(ActiveGameplayEffect effect, float dt)
        {
            GameplayEffectDefinition definition = effect.Definition;
            double elapsed = Math.Min(dt, effect.DurationRemaining);
            if (!effect.IsSuspended && definition.Period > 0f)
            {
                effect.PeriodRemaining -= elapsed;
                while (effect.PeriodRemaining <= 0d)
                {
                    double nextPeriod = effect.PeriodRemaining + definition.Period;
                    if (nextPeriod <= effect.PeriodRemaining)
                        throw new InvalidOperationException("周期过短，无法在当前步长中推进。");
                    PrepareExecution(definition, effect.Source, effect.StackCount, false);
                    _attributes.Commit(_attributeChanges);
                    Emit(definition, GameplayCueEventType.Executed, effect.SourceId, effect.Handle);
                    effect.PeriodRemaining = nextPeriod;
                }
            }

            effect.DurationRemaining -= elapsed;
            if (effect.DurationRemaining <= 0d) RemoveEffect(effect);
        }

        private bool PrepareExecution(GameplayEffectDefinition definition, AbilitySystemCore source, int stacks,
            bool checkAffordability, float magnitude = 0f, int contextId = 0)
        {
            _modifiers.Clear();
            foreach (AttributeModifier modifier in definition.Modifiers)
                for (int stack = 0; stack < stacks; stack++) _modifiers.Add(modifier);
            if (definition.Execution != null)
            {
                var context = new GameplayEffectExecutionContext(source, this, stacks, magnitude, contextId);
                definition.Execution.Execute(in context, _modifiers);
                foreach (AttributeModifier modifier in _modifiers) _attributes.Require(modifier.Attribute);
            }
            return _attributes.TryPrepare(_modifiers, checkAffordability, _attributeChanges);
        }

        private bool MeetsApplicationRequirements(GameplayEffectDefinition definition) =>
            HasAll(definition.ApplicationRequiredTags) && !HasAny(definition.ApplicationBlockedTags);

        private void RefreshPersistentEffects()
        {
            foreach (ActiveGameplayEffect effect in _effects)
                effect.IsSuspended = !HasAll(effect.Definition.OngoingRequiredTags);
            _attributes.RebuildPersistent(_effects);
        }

        private void ValidateEffect(GameplayEffectDefinition definition)
        {
            ValidateTags(definition.EffectTags);
            ValidateTags(definition.ApplicationRequiredTags);
            ValidateTags(definition.ApplicationBlockedTags);
            ValidateTags(definition.OngoingRequiredTags);
            ValidateTags(definition.GrantedTags);
            ValidateTags(definition.RemoveEffectsWithTags);
            ValidateTags(definition.CueTags);
            foreach (AttributeModifier modifier in definition.Modifiers) _attributes.Require(modifier.Attribute);
        }

        private void Emit(GameplayEffectDefinition definition, GameplayCueEventType type, int sourceId,
            ActiveGameplayEffectHandle handle)
        {
            if (CueTriggered == null) return;
            foreach (GameplayTag tag in definition.CueTags)
                _pendingCues.Enqueue(new GameplayCueEvent(tag, type, definition.CueMagnitude, sourceId, ActorId, handle));
        }
    }
}
