namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>提供单次激活的宿主和结束入口，失效上下文无法结束后续激活。</summary>
    public readonly struct GameplayAbilityContext
    {
        internal GameplayAbilityContext(AbilitySystemCore system, GameplayAbilitySpec spec,
            long activationId, in GameplayEventData triggerEvent)
        {
            System = system;
            Spec = spec;
            ActivationId = activationId;
            TriggerEvent = triggerEvent;
        }

        public AbilitySystemCore System { get; }
        public GameplayAbilitySpec Spec { get; }
        public GameplayEventData TriggerEvent { get; }
        public bool HasTriggerEvent => TriggerEvent.EventTag.IsValid;
        internal long ActivationId { get; }
        public bool IsActive => ActivationId != 0 && Spec.Context.ActivationId == ActivationId;
        public bool End() => System != null && System.FinishAbility(this, false);
        public bool Cancel() => System != null && System.FinishAbility(this, true);
    }
}
