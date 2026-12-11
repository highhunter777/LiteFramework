using System;
using System.Collections.Generic;
using LiteFramework.Core.Clock;

namespace LiteFramework.Core.Logging
{
    /// <summary>
    /// 按类别缓存记录器，并将日志分发给已配置的接收器。
    /// </summary>
    public sealed class LoggerFactory : ILoggerFactory
    {
        private readonly Dictionary<string, ILogger> _loggers = new(StringComparer.Ordinal);
        private readonly ILogSink[] _sinks;
        private readonly LogLevel _minimumLevel;
        private readonly ITimeProvider _time;
        private readonly Action<Exception> _onSinkError;

        public LoggerFactory(IReadOnlyList<ILogSink> sinks, LogLevel minimumLevel = LogLevel.Info,
            ITimeProvider timeProvider = null, Action<Exception> onSinkError = null)
        {
            if (sinks == null) throw new ArgumentNullException(nameof(sinks));
            if ((uint)minimumLevel > (uint)LogLevel.Fatal) throw new ArgumentOutOfRangeException(nameof(minimumLevel));
            _sinks = new ILogSink[sinks.Count];
            for (int i = 0; i < sinks.Count; i++)
                _sinks[i] = sinks[i] ?? throw new ArgumentException("Sinks cannot contain null.", nameof(sinks));
            _minimumLevel = minimumLevel;
            _time = timeProvider ?? new SystemTimeProvider();
            _onSinkError = onSinkError;
        }

        public ILogger CreateLogger(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) throw new ArgumentException("A category is required.", nameof(category));
            lock (_loggers)
            {
                if (!_loggers.TryGetValue(category, out var logger))
                {
                    logger = new CategoryLogger(this, category);
                    _loggers.Add(category, logger);
                }
                return logger;
            }
        }

        /// <summary>
        /// 向接收器分发带有固定类别的日志。
        /// </summary>
        private sealed class CategoryLogger : ILogger
        {
            private readonly LoggerFactory _factory;
            private readonly string _category;

            public CategoryLogger(LoggerFactory factory, string category)
            {
                _factory = factory;
                _category = category;
            }

            public bool IsEnabled(LogLevel level) => level >= _factory._minimumLevel && level <= LogLevel.Fatal
                && _factory._sinks.Length != 0;

            public void Write(LogLevel level, string message, Exception exception = null)
            {
                if (!IsEnabled(level)) return;
                var entry = new LogEntry(_factory._time.UtcNow, level, _category, message, exception);
                foreach (var sink in _factory._sinks)
                {
                    try { sink.Write(in entry); }
                    catch (Exception error)
                    {
                        if (_factory._onSinkError == null) continue;
                        try { _factory._onSinkError(error); }
                        catch (Exception) { /* 错误处理回调失败时继续写入其他接收器。 */ }
                    }
                }
            }
        }
    }
}
