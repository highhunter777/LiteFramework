namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>记录持续效果在查询时的状态和来源。</summary>
    public readonly struct ActiveEffectDiagnostic
    {
        internal ActiveEffectDiagnostic(ActiveGameplayEffect effect)
        {
            Handle = effect.Handle;
            Definition = effect.Definition;
            RemainingDuration = effect.RemainingDuration;
            TotalDuration = Definition.DurationPolicy == GameplayEffectDurationPolicy.Infinite
                ? float.PositiveInfinity : Definition.Duration;
            StackCount = effect.StackCount;
            IsSuspended = effect.IsSuspended;
            Instigator = effect.Source;
        }

        public ActiveGameplayEffectHandle Handle { get; }
        public GameplayEffectDefinition Definition { get; }
        public float RemainingDuration { get; }
        public float TotalDuration { get; }
        public int StackCount { get; }
        public bool IsSuspended { get; }
        /// <summary>创建此实例的施加者。按目标叠层时保留该施加者。</summary>
        public AbilitySystemCore Instigator { get; }
    }
}
