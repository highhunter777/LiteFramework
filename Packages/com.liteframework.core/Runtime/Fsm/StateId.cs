// Responsibility: Provides hierarchical state machine behavior for the LiteFramework core.
using System;

namespace LiteFramework.Core.Fsm
{
    /// <summary>
    /// 强类型状态标识符（readonly struct + IEquatable 防装箱，替代裸 int / string）。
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
