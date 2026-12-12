namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>提供单次激活的宿主和结束入口，失效上下文无法结束后续激活。</summary>
    public sealed class GameplayAbilityContext
    {
        internal GameplayAbilityContext(AbilitySystemCore system, GameplayAbilitySpec spec)
        {
            System = system;
            Spec = spec;
        }

        public AbilitySystemCore System { get; }
        public GameplayAbilitySpec Spec { get; }
        public bool IsActive => Spec.Context == this;
        public bool End() => System.FinishAbility(this, false);
        public bool Cancel() => System.FinishAbility(this, true);
    }
}
