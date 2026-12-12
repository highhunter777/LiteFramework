namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>描述持续提示启用、瞬时执行以及持续提示移除。</summary>
    public enum GameplayCueEventType
    {
        OnActive,
        Executed,
        Removed
    }

    /// <summary>携带表现提示及其来源、目标和持续效果身份。</summary>
    public readonly struct GameplayCueEvent
    {
        public GameplayCueEvent(GameplayTag cueTag, GameplayCueEventType eventType, float magnitude,
            int sourceId, int targetId, ActiveGameplayEffectHandle effectHandle = default)
        {
            CueTag = cueTag;
            EventType = eventType;
            Magnitude = magnitude;
            SourceId = sourceId;
            TargetId = targetId;
            EffectHandle = effectHandle;
        }

        public GameplayTag CueTag { get; }
        public GameplayCueEventType EventType { get; }
        public float Magnitude { get; }
        public int SourceId { get; }
        public int TargetId { get; }
        public ActiveGameplayEffectHandle EffectHandle { get; }
    }
}
