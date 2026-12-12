using System;

namespace LiteFramework.UI.Core.Contracts
{
    /// <summary>标识一个视图实例的某轮展示。</summary>
    public readonly struct UiWindowHandle : IEquatable<UiWindowHandle>
    {
        internal UiWindowHandle(Guid id, string key, long generation)
        {
            Id = id;
            Key = key;
            Generation = generation;
        }

        public Guid Id { get; }
        public string Key { get; }
        public long Generation { get; }
        public bool IsValid => Id != Guid.Empty && Generation > 0;

        public bool Equals(UiWindowHandle other) => Id == other.Id && Generation == other.Generation;
        public override bool Equals(object obj) => obj is UiWindowHandle other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Id, Generation);
        public static bool operator ==(UiWindowHandle left, UiWindowHandle right) => left.Equals(right);
        public static bool operator !=(UiWindowHandle left, UiWindowHandle right) => !left.Equals(right);
    }
}
