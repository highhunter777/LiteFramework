using System;

namespace LiteFramework.Audio.Core
{
    using Contracts;

    /// <summary>检查音频接口共享的参数约束。</summary>
    internal static class AudioValues
    {
        internal static readonly AudioBus[] Buses = (AudioBus[])Enum.GetValues(typeof(AudioBus));

        internal static string Required(string value, string name) =>
            !string.IsNullOrWhiteSpace(value) ? value : throw new ArgumentException("必须提供非空标识。", name);

        internal static float Finite(float value, string name) =>
            !float.IsNaN(value) && !float.IsInfinity(value) ? value : throw new ArgumentOutOfRangeException(name);

        internal static float Unit(float value, string name) =>
            value >= 0f && value <= 1f ? value : throw new ArgumentOutOfRangeException(name);

        internal static float NonNegative(float value, string name) =>
            value >= 0f && value < float.PositiveInfinity ? value : throw new ArgumentOutOfRangeException(name);

        internal static int Bus(AudioBus bus, string name)
        {
            int index = (int)bus;
            return (uint)index < (uint)Buses.Length ? index : throw new ArgumentOutOfRangeException(name);
        }
    }
}
