using System;

namespace LiteFramework.Core.Logging
{
    /// <summary>
    /// 接收一条结构化日志记录。
    /// </summary>
    public interface ILogSink
    {
        void Write(in LogEntry entry);
    }

    /// <summary>
    /// 记录日志时间、级别、类别、正文和异常。
    /// </summary>
    public readonly struct LogEntry
    {
        public LogEntry(DateTimeOffset timestamp, LogLevel level, string category, string message, Exception exception)
        {
            Timestamp = timestamp;
            Level = level;
            Category = category;
            Message = message;
            Exception = exception;
        }

        public DateTimeOffset Timestamp { get; }
        public LogLevel Level { get; }
        public string Category { get; }
        public string Message { get; }
        public Exception Exception { get; }
    }
}
