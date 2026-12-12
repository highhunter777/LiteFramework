using System;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>标识宿主授予的一项技能。</summary>
    public readonly struct GameplayAbilitySpecHandle : IEquatable<GameplayAbilitySpecHandle>
    {
        internal GameplayAbilitySpecHandle(AbilitySystemCore owner, long id)
        {
            Owner = owner;
            Id = id;
        }

        internal AbilitySystemCore Owner { get; }
        public long Id { get; }
        public bool IsValid => Owner != null;
        public bool Equals(GameplayAbilitySpecHandle other) => Owner == other.Owner && Id == other.Id;
        public override bool Equals(object obj) => obj is GameplayAbilitySpecHandle other && Equals(other);
        public override int GetHashCode() => unchecked((Owner?.GetHashCode() ?? 0) * 397 ^ Id.GetHashCode());
        public static bool operator ==(GameplayAbilitySpecHandle left, GameplayAbilitySpecHandle right) => left.Equals(right);
        public static bool operator !=(GameplayAbilitySpecHandle left, GameplayAbilitySpecHandle right) => !left.Equals(right);
    }
}
