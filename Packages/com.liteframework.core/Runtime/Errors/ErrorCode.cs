using System;

namespace LiteFramework.Core.Errors
{
    /// <summary>
    /// 以可比较的字符串标识具体错误。
    /// </summary>
    public readonly struct ErrorCode : IEquatable<ErrorCode>
    {
        public ErrorCode(string value) { Value = string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("An error code is required.", nameof(value)) : value; }
        public string Value { get; }
        public bool Equals(ErrorCode other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is ErrorCode other && Equals(other);
        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value ?? string.Empty;
        public static bool operator ==(ErrorCode left, ErrorCode right) => left.Equals(right);
        public static bool operator !=(ErrorCode left, ErrorCode right) => !left.Equals(right);
    }

}
