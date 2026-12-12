using System;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>在宿主内定位一个生效效果，并以代次拒绝失效句柄。</summary>
    public readonly struct ActiveGameplayEffectHandle : IEquatable<ActiveGameplayEffectHandle>
    {
        internal ActiveGameplayEffectHandle(AbilitySystemCore owner, int id, long generation)
        {
            Owner = owner;
            Id = id;
            Generation = generation;
        }

        internal AbilitySystemCore Owner { get; }
        public int Id { get; }
        public long Generation { get; }
        public bool IsValid => Owner != null;
        public bool Equals(ActiveGameplayEffectHandle other) =>
            Owner == other.Owner && Id == other.Id && Generation == other.Generation;
        public override bool Equals(object obj) => obj is ActiveGameplayEffectHandle other && Equals(other);
        public override int GetHashCode() => unchecked(((Owner?.GetHashCode() ?? 0) * 397 ^ Id) * 397 ^ Generation.GetHashCode());
        public static bool operator ==(ActiveGameplayEffectHandle left, ActiveGameplayEffectHandle right) => left.Equals(right);
        public static bool operator !=(ActiveGameplayEffectHandle left, ActiveGameplayEffectHandle right) => !left.Equals(right);
    }
}
