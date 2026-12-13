namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>关联一次技能授予及其当前激活状态。</summary>
    public sealed class GameplayAbilitySpec
    {
        internal GameplayAbilitySpec(GameplayAbilitySpecHandle handle, GameplayAbilityDefinition definition, IGameplayAbility ability)
        {
            Handle = handle;
            Definition = definition;
            Ability = ability;
        }

        public GameplayAbilitySpecHandle Handle { get; }
        public GameplayAbilityDefinition Definition { get; }
        public bool IsActive => Context.ActivationId != 0;
        internal IGameplayAbility Ability { get; }
        internal GameplayAbilityContext Context { get; set; }
        internal bool IsEnding { get; set; }
        internal bool IsStarting { get; set; }
        internal bool OwnsTags { get; set; }
    }
}
