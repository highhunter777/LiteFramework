using LiteFramework.Core.Buffers;

namespace LiteFramework.Core.Logging
{
    /// <summary>
    /// 在固定容量的环形缓冲区中保留最近的日志。
    /// </summary>
    public sealed class RingBufferLogSink : ILogSink
    {
        private readonly RingBuffer<LogEntry> _entries;

        public RingBufferLogSink(int capacity) => _entries = new RingBuffer<LogEntry>(capacity);

        public void Write(in LogEntry entry)
        {
            lock (_entries) _entries.Push(in entry);
        }

        public LogEntry[] Snapshot()
        {
            lock (_entries)
            {
                var snapshot = new LogEntry[_entries.Count];
                _entries.CopyTo(snapshot);
                return snapshot;
            }
        }
    }
}
