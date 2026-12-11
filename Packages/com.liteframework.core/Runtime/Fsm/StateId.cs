using System;

namespace LiteFramework.Core.Fsm
{
    /// <summary>
    /// 以可比较的整数标识状态。
    /// </summary>
    public readonly struct StateId : IEquatable<StateId>
    {
        public readonly int Value;

        public StateId(int value) => Value = value;

        public bool Equals(StateId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is StateId other && Equals(other);
        public override int GetHashCode() => Value;
        public override string ToString() => $"StateId({Value})";

        public static bool operator ==(StateId left, StateId right) => left.Equals(right);
        public static bool operator !=(StateId left, StateId right) => !left.Equals(right);
    }
}
