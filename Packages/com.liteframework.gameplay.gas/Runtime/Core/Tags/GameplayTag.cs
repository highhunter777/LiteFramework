using System;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>标识注册表中的一个层级标签。</summary>
    public readonly struct GameplayTag : IEquatable<GameplayTag>
    {
        internal GameplayTag(GameplayTagRegistry registry, int id, string name)
        {
            Registry = registry;
            Id = id;
            Name = name;
        }

        internal GameplayTagRegistry Registry { get; }
        public int Id { get; }
        public string Name { get; }
        public bool IsValid => Registry != null;

        public bool Equals(GameplayTag other) => Id == other.Id && Registry == other.Registry;
        public override bool Equals(object obj) => obj is GameplayTag other && Equals(other);
        public override int GetHashCode() => unchecked((Registry?.GetHashCode() ?? 0) * 397 ^ Id);
        public override string ToString() => Name ?? string.Empty;
        public static bool operator ==(GameplayTag left, GameplayTag right) => left.Equals(right);
        public static bool operator !=(GameplayTag left, GameplayTag right) => !left.Equals(right);
    }
}
