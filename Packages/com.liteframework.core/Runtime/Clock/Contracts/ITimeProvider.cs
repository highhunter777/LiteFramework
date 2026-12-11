using System;

namespace LiteFramework.Core.Clock
{
    /// <summary>
    /// 提供当前的协调世界时。
    /// </summary>
    public interface ITimeProvider
    {
        DateTimeOffset UtcNow { get; }
        long UnixTimeMilliseconds { get; }
        long GetTimestamp();
        TimeSpan GetElapsedTime(long startTimestamp, long endTimestamp);
        TimeSpan GetElapsedTime(long startTimestamp);
    }
}
