using System;

namespace LiteFramework.Core.Clock
{
    /// <summary>
    /// 提供可由调用方控制的测试时钟。
    /// </summary>
    public sealed class FakeTimeProvider : ITimeProvider
    {
        private readonly DateTimeOffset _start;
        private long _ticks;

        public FakeTimeProvider(DateTimeOffset? start = null)
        {
            _start = (start ?? DateTimeOffset.UnixEpoch).ToUniversalTime();
        }

        public DateTimeOffset UtcNow => _start.AddTicks(_ticks);
        public long UnixTimeMilliseconds => UtcNow.ToUnixTimeMilliseconds();
        public long GetTimestamp() => _ticks;
        public TimeSpan GetElapsedTime(long startTimestamp, long endTimestamp) =>
            TimeSpan.FromTicks(checked(endTimestamp - startTimestamp));
        public TimeSpan GetElapsedTime(long startTimestamp) => GetElapsedTime(startTimestamp, GetTimestamp());

        public void Advance(TimeSpan elapsed)
        {
            if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
            long ticks = checked(_ticks + elapsed.Ticks);
            _start.AddTicks(ticks);
            _ticks = ticks;
        }
    }
}
