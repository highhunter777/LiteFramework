namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>定义技能的业务激活条件和运行生命周期。</summary>
    public interface IGameplayAbility
    {
        /// <summary>只读检查本次激活是否可用。</summary>
        bool CanActivate(GameplayAbilityContext context);
        void Activate(GameplayAbilityContext context);
        void Tick(GameplayAbilityContext context, float fixedDeltaTime);
        /// <summary>在技能被打断时调用，随后仍会调用结束回调。</summary>
        void Cancel(GameplayAbilityContext context);
        void End(GameplayAbilityContext context);
    }
}
