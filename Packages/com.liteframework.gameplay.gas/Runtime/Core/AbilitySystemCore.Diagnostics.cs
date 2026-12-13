using System;
using System.Collections.Generic;

namespace LiteFramework.Gameplay.Gas.Core
{
    public sealed partial class AbilitySystemCore
    {
        /// <summary>清空缓冲区并按施加顺序填入当前持续效果，包括周期和挂起效果。</summary>
        public void FillActiveEffectSnapshots(List<ActiveEffectDiagnostic> buffer)
        {
            EnsureOpen();
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            buffer.Clear();
            foreach (ActiveGameplayEffect effect in _effects)
                buffer.Add(new ActiveEffectDiagnostic(effect));
        }

        /// <summary>返回当前属性值，并按实际聚合顺序列出持续修饰器及其叠层。</summary>
        /// <remarks>周期和瞬时执行已写入基础值。自定义聚合器及钳制由属性集决定最终结果。</remarks>
        public AttributeValue FillAttributeModifierBreakdown(AttributeId attributeId, List<AttributeModifierContribution> buffer)
        {
            EnsureOpen();
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            AttributeValue value = _attributes.Get(attributeId);
            buffer.Clear();
            foreach (ActiveGameplayEffect effect in _effects)
            {
                if (!effect.ContributesPersistentModifiers) continue;
                foreach (AttributeModifier modifier in effect.Definition.Modifiers)
                    if (modifier.Attribute == attributeId)
                        buffer.Add(new AttributeModifierContribution(effect, in modifier));
            }
            return value;
        }

        /// <summary>返回手动激活的只读预检结果。未知句柄返回 false 并清空标签缓冲区。</summary>
        /// <remarks>只有通过普通标签及生命周期检查后才调用 CanActivate 和消耗预检。</remarks>
        public bool DiagnoseAbilityActivation(GameplayAbilitySpecHandle handle, List<GameplayTag> blockedByTagsBuffer,
            out AbilityActivationDiagnosis diagnosis)
        {
            EnsureOpen();
            if (blockedByTagsBuffer == null) throw new ArgumentNullException(nameof(blockedByTagsBuffer));
            blockedByTagsBuffer.Clear();
            diagnosis = default;
            if (!TryGetAbility(handle, out GameplayAbilitySpec spec)) return false;

            GameplayAbilityDefinition definition = spec.Definition;
            foreach (GameplayTag tag in definition.ActivationBlockedTags)
                if (_tags.HasTag(tag)) blockedByTagsBuffer.Add(tag);

            bool onCooldown = IsOnCooldown(definition);
            bool missingRequiredTags = !HasAll(definition.ActivationRequiredTags);
            bool blockedByActiveAbility = IsBlockedByActiveAbility(definition);
            bool canActivateEvaluated = !_closing && !spec.IsActive && !spec.IsEnding && !onCooldown &&
                !missingRequiredTags && blockedByTagsBuffer.Count == 0 && !blockedByActiveAbility;
            bool rejectedByCanActivate = false;
            bool cooldownEffectBlocked = false;
            bool costBlocked = false;
            if (canActivateEvaluated)
            {
                var context = new GameplayAbilityContext(this, spec, 0, default);
                rejectedByCanActivate = !spec.Ability.CanActivate(context);
                if (!rejectedByCanActivate)
                {
                    cooldownEffectBlocked = !MeetsCooldownRequirements(definition);
                    if (!cooldownEffectBlocked) costBlocked = !PrepareAbilityCost(definition);
                }
            }

            diagnosis = new AbilityActivationDiagnosis(spec.IsActive, spec.IsEnding, onCooldown,
                onCooldown ? GetRemainingCooldown(definition.CooldownTag) : 0f, missingRequiredTags,
                blockedByTagsBuffer.Count != 0, blockedByActiveAbility, canActivateEvaluated,
                rejectedByCanActivate, cooldownEffectBlocked, costBlocked);
            return true;
        }

        private float GetRemainingCooldown(GameplayTag cooldownTag)
        {
            float remaining = 0f;
            foreach (ActiveGameplayEffect effect in _effects)
            {
                foreach (GameplayTag tag in effect.Definition.GrantedTags)
                {
                    if (!_tags.Registry.MatchesTag(tag, cooldownTag)) continue;
                    remaining = Math.Max(remaining, effect.RemainingDuration);
                    break;
                }
            }
            return remaining;
        }
    }
}
