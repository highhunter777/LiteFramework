using System;
using System.Diagnostics;

namespace LiteFramework.Core.Clock
{
    /// <summary>
    /// 从系统时钟读取协调世界时。
    /// </summary>
    public sealed class SystemTimeProvider : ITimeProvider
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
        public long UnixTimeMilliseconds => UtcNow.ToUnixTimeMilliseconds();
        public long GetTimestamp() => Stopwatch.GetTimestamp();
        public TimeSpan GetElapsedTime(long startTimestamp, long endTimestamp) =>
            TimeSpan.FromSeconds((double)(endTimestamp - startTimestamp) / Stopwatch.Frequency);
        public TimeSpan GetElapsedTime(long startTimestamp) => GetElapsedTime(startTimestamp, GetTimestamp());
    }
}
