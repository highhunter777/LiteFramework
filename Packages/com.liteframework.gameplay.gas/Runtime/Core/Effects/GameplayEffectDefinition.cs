using System;
using LiteFramework.Core.Utils;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>规定效果的生存期。</summary>
    public enum GameplayEffectDurationPolicy
    {
        Instant,
        HasDuration,
        Infinite
    }

    /// <summary>规定相同效果在目标上的叠层范围。</summary>
    public enum GameplayEffectStackingPolicy
    {
        None,
        AggregateBySource,
        AggregateByTarget
    }

    /// <summary>描述可复用的效果配置，同一实例标识同一种效果。</summary>
    public sealed class GameplayEffectDefinition
    {
        private readonly AttributeModifier[] _modifiers;
        private readonly GameplayTag[] _effectTags;
        private readonly GameplayTag[] _applicationRequiredTags;
        private readonly GameplayTag[] _applicationBlockedTags;
        private readonly GameplayTag[] _ongoingRequiredTags;
        private readonly GameplayTag[] _grantedTags;
        private readonly GameplayTag[] _removeEffectsWithTags;
        private readonly GameplayTag[] _cueTags;

        public GameplayEffectDefinition(GameplayEffectDurationPolicy durationPolicy = GameplayEffectDurationPolicy.Instant,
            AttributeModifier[] modifiers = null, float duration = 0f, float period = 0f,
            GameplayEffectStackingPolicy stackingPolicy = GameplayEffectStackingPolicy.None,
            int maxStacks = 1, bool refreshDurationOnStack = false,
            GameplayTag[] effectTags = null, GameplayTag[] applicationRequiredTags = null,
            GameplayTag[] applicationBlockedTags = null, GameplayTag[] ongoingRequiredTags = null,
            GameplayTag[] grantedTags = null, GameplayTag[] removeEffectsWithTags = null, GameplayTag[] cueTags = null,
            IGameplayEffectExecution execution = null, float cueMagnitude = 0f)
        {
            if (durationPolicy < GameplayEffectDurationPolicy.Instant || durationPolicy > GameplayEffectDurationPolicy.Infinite)
                throw new ArgumentOutOfRangeException(nameof(durationPolicy));
            if (stackingPolicy < GameplayEffectStackingPolicy.None || stackingPolicy > GameplayEffectStackingPolicy.AggregateByTarget)
                throw new ArgumentOutOfRangeException(nameof(stackingPolicy));
            if (maxStacks <= 0) throw new ArgumentOutOfRangeException(nameof(maxStacks));
            Duration = Guard.NonNegativeFinite(duration, nameof(duration));
            Period = Guard.NonNegativeFinite(period, nameof(period));
            if ((durationPolicy == GameplayEffectDurationPolicy.HasDuration) != (Duration > 0f))
                throw new ArgumentException("只有限时效果需要正持续时间。", nameof(duration));
            if (durationPolicy == GameplayEffectDurationPolicy.Instant &&
                (Period > 0f || stackingPolicy != GameplayEffectStackingPolicy.None ||
                 (ongoingRequiredTags?.Length ?? 0) > 0 || (grantedTags?.Length ?? 0) > 0))
                throw new ArgumentException("瞬时效果不能配置周期、叠层、持续条件或授予标签。", nameof(durationPolicy));
            if (durationPolicy != GameplayEffectDurationPolicy.Instant && Period == 0f && execution != null)
                throw new ArgumentException("自定义执行器需要瞬时或周期效果。", nameof(execution));

            DurationPolicy = durationPolicy;
            StackingPolicy = stackingPolicy;
            MaxStacks = maxStacks;
            RefreshDurationOnStack = refreshDurationOnStack;
            Execution = execution;
            CueMagnitude = GasValidation.Finite(cueMagnitude, nameof(cueMagnitude));
            _modifiers = modifiers == null ? Array.Empty<AttributeModifier>() : (AttributeModifier[])modifiers.Clone();
            _effectTags = GasValidation.CopyTags(effectTags);
            _applicationRequiredTags = GasValidation.CopyTags(applicationRequiredTags);
            _applicationBlockedTags = GasValidation.CopyTags(applicationBlockedTags);
            _ongoingRequiredTags = GasValidation.CopyTags(ongoingRequiredTags);
            _grantedTags = GasValidation.CopyTags(grantedTags);
            _removeEffectsWithTags = GasValidation.CopyTags(removeEffectsWithTags);
            _cueTags = GasValidation.CopyTags(cueTags);
        }

        public GameplayEffectDurationPolicy DurationPolicy { get; }
        /// <summary>按同一定义引用共用实例。None 始终创建独立实例，AggregateBySource 还要求来源相同。</summary>
        public GameplayEffectStackingPolicy StackingPolicy { get; }
        public float Duration { get; }
        public float Period { get; }
        public int MaxStacks { get; }
        /// <summary>重复施加时重置限时实例的剩余时长，包括到达层数上限后。周期计时保持原进度。</summary>
        public bool RefreshDurationOnStack { get; }
        public float CueMagnitude { get; }
        public IGameplayEffectExecution Execution { get; }
        public ReadOnlySpan<AttributeModifier> Modifiers => _modifiers;
        public ReadOnlySpan<GameplayTag> EffectTags => _effectTags;
        public ReadOnlySpan<GameplayTag> ApplicationRequiredTags => _applicationRequiredTags;
        public ReadOnlySpan<GameplayTag> ApplicationBlockedTags => _applicationBlockedTags;
        public ReadOnlySpan<GameplayTag> OngoingRequiredTags => _ongoingRequiredTags;
        public ReadOnlySpan<GameplayTag> GrantedTags => _grantedTags;
        public ReadOnlySpan<GameplayTag> RemoveEffectsWithTags => _removeEffectsWithTags;
        public ReadOnlySpan<GameplayTag> CueTags => _cueTags;
    }
}
