namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>保存生效效果的来源、叠层和显式计时器。</summary>
    public sealed class ActiveGameplayEffect
    {
        internal ActiveGameplayEffect(ActiveGameplayEffectHandle handle, GameplayEffectDefinition definition, AbilitySystemCore source)
        {
            Handle = handle;
            Definition = definition;
            Source = source;
            DurationRemaining = definition.DurationPolicy == GameplayEffectDurationPolicy.Infinite
                ? double.PositiveInfinity : definition.Duration;
            PeriodRemaining = definition.Period;
        }

        public ActiveGameplayEffectHandle Handle { get; }
        public GameplayEffectDefinition Definition { get; }
        public int SourceId => Source.ActorId;
        public float RemainingDuration => (float)DurationRemaining;
        public float TimeUntilPeriod => (float)PeriodRemaining;
        public int StackCount { get; internal set; } = 1;
        public bool IsSuspended { get; internal set; }

        internal AbilitySystemCore Source { get; }
        internal bool ContributesPersistentModifiers => !IsSuspended && Definition.Period == 0f;
        internal double DurationRemaining { get; set; }
        internal double PeriodRemaining { get; set; }
    }
}
