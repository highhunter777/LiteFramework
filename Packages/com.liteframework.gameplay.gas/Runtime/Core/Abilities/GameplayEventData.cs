namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>提供一次玩法事件的标签、参与者和业务载荷。</summary>
    public readonly struct GameplayEventData
    {
        public GameplayEventData(GameplayTag eventTag, AbilitySystemCore instigator = null,
            AbilitySystemCore target = null, float magnitude = 0f, object context = null, int contextId = 0)
        {
            EventTag = eventTag;
            Instigator = instigator;
            Target = target;
            Magnitude = GasValidation.Finite(magnitude, nameof(magnitude));
            Context = context;
            ContextId = contextId;
        }

        public GameplayTag EventTag { get; }
        public AbilitySystemCore Instigator { get; }
        public AbilitySystemCore Target { get; }
        public float Magnitude { get; }
        public object Context { get; }
        public int ContextId { get; }
    }
}
