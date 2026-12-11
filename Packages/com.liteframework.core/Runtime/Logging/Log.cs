// Responsibility: Defines category-based logging contracts and a stateless logging facade.
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace LiteFramework.Core.Logging
{
    public interface ILog : ILogger
    {
        bool IsEnabled(LogLevel level);
        IDisposable BeginScope(in LogScope scope);
        IReadOnlyList<LogEntry> Recent { get; }
        int ErrorCount { get; }
        string CurrentSessionId { get; }
        IDisposable BindContextProvider(Func<LogFields> provider);
        void SetHelper(ILogWriter helper);
        void SetSink(ILogSink sink);
        void SetOutputLevel(LogLevel min);
    }

    public enum LogLevel { Info, Warning, Error, Fatal }
    public interface ILogWriter { void Log(LogLevel level, string message); }
    public interface ILogSink { void Write(in LogEntry entry); }

    public readonly struct LogScope
    {
        public readonly string SessionId;
        public readonly LogFields Fields;
        public LogScope(string sessionId = null, LogFields fields = null) { SessionId = sessionId; Fields = fields; }
    }

    public readonly struct LogEntry
    {
        public readonly LogLevel Level;
        public readonly long Tick;
        public readonly string Category;
        public readonly string Message;
        public readonly string SessionId;
        public readonly LogFields Fields;
        public LogEntry(LogLevel level, long tick, string category, string message, string sessionId, LogFields fields = null)
        { Level = level; Tick = tick; Category = category ?? string.Empty; Message = message ?? string.Empty; SessionId = sessionId; Fields = fields ?? LogFields.Empty; }
    }

    public static class Log
    {
        public static CategoryLogger For(string category) => new CategoryLogger(category, new TraceLogger());
        public static CategoryLogger For(string category, ILogger logger) => new CategoryLogger(category, logger);
    }

    public readonly struct CategoryLogger
    {
        private readonly string _category;
        private readonly ILogger _logger;
        internal CategoryLogger(string category, ILogger logger)
        { _category = string.IsNullOrWhiteSpace(category) ? throw new ArgumentException("A log category is required.", nameof(category)) : category; _logger = logger ?? throw new ArgumentNullException(nameof(logger)); }
        public void Info(string message) => _logger.Write(LogLevel.Info, _category, message);
        public void Warning(string message) => _logger.Write(LogLevel.Warning, _category, message);
        public void Error(string message, Exception exception = null) => _logger.Write(LogLevel.Error, _category, message, exception);
        public void Fatal(string message, Exception exception = null) => _logger.Write(LogLevel.Fatal, _category, message, exception);
    }

    internal sealed class TraceLogger : ILogger
    {
        public void Write(LogLevel level, string category, string message, Exception exception = null)
            => Trace.WriteLine($"[{level}][{category}] {message} {exception}");
    }
}
