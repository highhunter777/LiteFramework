using System;

namespace LiteFramework.Core.Asset
{
    /// <summary>保存按序号比较的资源或场景键。</summary>
    public readonly struct AssetKey : IEquatable<AssetKey>, IComparable<AssetKey>
    {
        private readonly string _value;

        public AssetKey(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("资源键不能为空。", nameof(value));
            _value = value;
        }

        public static AssetKey From(string value) => new AssetKey(value);
        public static AssetKey Empty => default;
        public string Value => _value ?? string.Empty;
        public bool IsValid => !string.IsNullOrWhiteSpace(_value);

        public bool Equals(AssetKey other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is AssetKey other && Equals(other);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        public int CompareTo(AssetKey other) => StringComparer.Ordinal.Compare(Value, other.Value);
        public override string ToString() => Value;

        public static bool operator ==(AssetKey left, AssetKey right) => left.Equals(right);
        public static bool operator !=(AssetKey left, AssetKey right) => !left.Equals(right);
    }
}
