// Responsibility: Provides LogService primitives for the LiteFramework core.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using LiteFramework.Core.Diagnostics;


namespace LiteFramework.Core.Logging
{
    /// <summary>
    /// 日志实例实现（B0）：环形缓冲 + 输出 helper + 结构化 sink + 作用域上下文。
    /// </summary>
    public sealed class LogService : ILog, ILogger
    {
        private const int Capacity = DiagnosticsDefaults.AuditRingCapacity;
        private readonly LogEntry[] _ring = new LogEntry[Capacity];
        private readonly object _ringGate = new object();
        private readonly RingView _recent;
        private int _start;
        private int _count;

        private ILogWriter _helper;
        private ILogSink _sink;
        private LogLevel _minOutput;
        private readonly LogLevel _defaultMinOutput;   // 构造给定的最低级别（ResetForTesting 复位到此）
        private readonly string _sessionId = Guid.NewGuid().ToString("N").Substring(0, 8);
        private Func<LogFields> _contextProvider;
        private ProviderBinding _binding;
        private readonly object _contextGate = new object();
        private readonly AsyncLocal<LogScope?> _scope = new AsyncLocal<LogScope?>();

        /// <param name="minOutput">最低输出级别：开发形态传 <see cref="LogLevel.Info"/>，发布形态保持默认
        /// <see cref="LogLevel.Warning"/>（装配点按 `DevBuildFacts.IsDevelopment` 传入；默认 = 历史 release 行为）。</param>
        public LogService(LogLevel minOutput = LogLevel.Warning, Func<LogFields> contextProvider = null)
        {
            _contextProvider = contextProvider;
            _recent = new RingView(this);
            _minOutput = minOutput;
            _defaultMinOutput = minOutput;
        }

        public bool IsEnabled(LogLevel level) => level >= _minOutput;

        public IReadOnlyList<LogEntry> Recent => _recent;
        public int ErrorCount { get; private set; }

        public string CurrentSessionId =>
            string.IsNullOrEmpty(_scope.Value?.SessionId) ? _sessionId : _scope.Value.Value.SessionId;

        public void SetHelper(ILogWriter helper) => _helper = helper;
        public void SetSink(ILogSink sink) => _sink = sink;
        public void SetOutputLevel(LogLevel min) => _minOutput = min;

        public IDisposable BindContextProvider(Func<LogFields> provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            lock (_contextGate)
            {
                _binding = new ProviderBinding(this, _binding, provider);
                return _binding;
            }
        }

        public IDisposable BeginScope(in LogScope scope)
        {
            LogScope? previous = _scope.Value;
            _scope.Value = new LogScope(scope.SessionId ?? previous?.SessionId,
                LogFields.Overlay(previous?.Fields, scope.Fields));
            return new Scope(this, previous);
        }

        public void Write(LogLevel level, string category, string message, Exception exception = null)
        {
            if (exception != null)
            {
                string exSummary = FormatExceptionCompact(exception);
                message = string.IsNullOrEmpty(message) ? exSummary : message + "\n" + exSummary;
            }
            if (message == null) message = string.Empty;

            Record(level, category, message);
            if (level >= LogLevel.Error) ErrorCount++;
            if (level < _minOutput || _helper == null) return;

            if (!string.IsNullOrEmpty(category)) message = $"[{category}] {message}";
            try { _helper.Log(level, message); }
            catch { /* 输出器故障不反噬业务；catch 内不可再 Log（递归） */ }
        }

        private static string FormatExceptionCompact(Exception ex)
        {
            string header = $"{ex.GetType().Name}: {ex.Message}";
            if (string.IsNullOrEmpty(ex.StackTrace)) return header;
            string[] lines = ex.StackTrace.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int take = Math.Min(lines.Length, 5);
            var sb = new System.Text.StringBuilder(header);
            for (int i = 0; i < take; i++)
                sb.Append('\n').Append(lines[i].Trim());
            if (lines.Length > take)
                sb.Append($"\n... (+{lines.Length - take} frames)");
            return sb.ToString();
        }

        private void Record(LogLevel level, string category, string message)
        {
            LogEntry entry;
            LogScope? scope = _scope.Value;
            string session = string.IsNullOrEmpty(scope?.SessionId) ? _sessionId : scope.Value.SessionId;
            LogFields fields = LogFields.Empty;
            try
            {
                Func<LogFields> provider;
                lock (_contextGate) provider = _binding?.Provider ?? _contextProvider;
                fields = provider?.Invoke() ?? LogFields.Empty;
            }
            catch { /* 上下文故障不影响日志记录。 */ }
            fields = LogFields.Overlay(fields, scope?.Fields);

            lock (_ringGate)
            {
                if (_count == Capacity)
                {
                    _ring[_start] = default;                 // 放开滚出条目的 string 引用
                    _start = (_start + 1) % Capacity;
                    _count--;
                }
                int tail = (_start + _count) % Capacity;
                entry = new LogEntry(level, Environment.TickCount, category, message,
                    session, fields);
                _ring[tail] = entry;
                _count++;
            }

            // 结构化出口：调用线程只做入队（实现契约），异常吞掉——日志设施故障不反噬业务。
            // 放在锁外：出口实现可能较慢/回调式，不能把任意代码带进环形缓冲的临界区。
            ILogSink sink = _sink;
            if (sink != null)
            {
                try { sink.Write(in entry); }
                catch { /* 同 helper：出口故障不影响记录/业务 */ }
            }
        }

        /// <summary>复位实例状态（测试/编辑器域重载用；生产不要调）。</summary>
        public void ResetForTesting()
        {
            _helper = null;
            _sink = null;
            ErrorCount = 0;
            lock (_ringGate)
            {
                Array.Clear(_ring, 0, _ring.Length);
                _start = 0;
                _count = 0;
            }
            lock (_contextGate) { _contextProvider = null; _binding = null; }
            _scope.Value = null;
            _minOutput = _defaultMinOutput;   // 复位到装配点给的级别（不再按编译宏猜）
        }

        private sealed class ProviderBinding : IDisposable
        {
            private readonly LogService _owner;
            private readonly ProviderBinding _previous;
            private bool _disposed;
            public Func<LogFields> Provider { get; }

            public ProviderBinding(LogService owner, ProviderBinding previous, Func<LogFields> provider)
            { _owner = owner; _previous = previous; Provider = provider; }

            public void Dispose()
            {
                lock (_owner._contextGate)
                {
                    if (_disposed) return;
                    _disposed = true;
                    while (_owner._binding != null && _owner._binding._disposed)
                        _owner._binding = _owner._binding._previous;
                }
            }
        }

        private sealed class Scope : IDisposable
        {
            private LogService _owner;
            private readonly LogScope? _previous;

            public Scope(LogService owner, LogScope? previous)
            {
                _owner = owner;
                _previous = previous;
            }

            public void Dispose()
            {
                if (_owner == null) return;
                _owner._scope.Value = _previous;
                _owner = null;
            }
        }

        /// <summary>线程安全只读视图：下标/计数逐次加锁；枚举取快照，迭代期间不撕裂。</summary>
        private sealed class RingView : IReadOnlyList<LogEntry>
        {
            private readonly LogService _owner;

            public RingView(LogService owner) { _owner = owner; }

            public LogEntry this[int i]
            {
                get
                {
                    lock (_owner._ringGate)
                    {
                        if (i < 0 || i >= _owner._count) throw new ArgumentOutOfRangeException(nameof(i));
                        return _owner._ring[(_owner._start + i) % Capacity];
                    }
                }
            }

            public int Count { get { lock (_owner._ringGate) return _owner._count; } }

            public IEnumerator<LogEntry> GetEnumerator()
                => ((IEnumerable<LogEntry>)Snapshot()).GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            private LogEntry[] Snapshot()
            {
                lock (_owner._ringGate)
                {
                    var copy = new LogEntry[_owner._count];
                    for (int i = 0; i < _owner._count; i++)
                        copy[i] = _owner._ring[(_owner._start + i) % Capacity];
                    return copy;
                }
            }
        }
    }
}
