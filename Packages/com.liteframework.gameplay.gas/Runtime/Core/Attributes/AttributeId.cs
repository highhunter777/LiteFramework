using System;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>按名称标识业务显式注册的属性。</summary>
    public readonly struct AttributeId : IEquatable<AttributeId>
    {
        public AttributeId(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("属性名不能为空。", nameof(name));
            Name = name;
        }

        public string Name { get; }
        public bool IsValid => Name != null;
        public bool Equals(AttributeId other) => StringComparer.Ordinal.Equals(Name, other.Name);
        public override bool Equals(object obj) => obj is AttributeId other && Equals(other);
        public override int GetHashCode() => Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name);
        public override string ToString() => Name ?? string.Empty;
        public static bool operator ==(AttributeId left, AttributeId right) => left.Equals(right);
        public static bool operator !=(AttributeId left, AttributeId right) => !left.Equals(right);
    }
}
