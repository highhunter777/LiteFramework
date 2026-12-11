using System;
using System.Collections.Generic;
using System.Text;

namespace LiteFramework.Editor.Validation
{
    /// <summary>
    /// 区分架构检查的通过、警告和错误结果。
    /// </summary>
    public enum ValidationSeverity
    {
        Pass,
        Warning,
        Error
    }

    /// <summary>
    /// 记录一项架构检查的范围、级别及说明。
    /// </summary>
    public sealed class ValidationEntry
    {
        public ValidationEntry(ValidationSeverity severity, string scope, string message)
        {
            Severity = severity;
            Scope = scope;
            Message = message;
        }

        public ValidationSeverity Severity { get; }
        public string Scope { get; }
        public string Message { get; }
    }

    /// <summary>
    /// 汇总包架构检查结果。
    /// </summary>
    public sealed class ValidationReport
    {
        private readonly List<ValidationEntry> _entries = new List<ValidationEntry>();

        public IReadOnlyList<ValidationEntry> Entries => _entries;
        public int PassCount { get; private set; }
        public int WarningCount { get; private set; }
        public int ErrorCount { get; private set; }
        public bool Success => ErrorCount == 0;

        public void Pass(string scope, string message)
        {
            PassCount++;
            _entries.Add(new ValidationEntry(ValidationSeverity.Pass, scope, message));
        }

        public void Warn(string scope, string message)
        {
            WarningCount++;
            _entries.Add(new ValidationEntry(ValidationSeverity.Warning, scope, message));
        }

        public void Error(string scope, string message)
        {
            ErrorCount++;
            _entries.Add(new ValidationEntry(ValidationSeverity.Error, scope, message));
        }

        public string BuildSummary(string title)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append('[').Append(title).Append("] ")
                .Append(Success ? "PASS" : "FAIL")
                .Append(" | errors=").Append(ErrorCount)
                .Append(" warnings=").Append(WarningCount)
                .Append(" passed=").Append(PassCount);

            for (int i = 0; i < _entries.Count; i++)
            {
                ValidationEntry entry = _entries[i];
                if (entry.Severity == ValidationSeverity.Pass)
                {
                    continue;
                }

                builder.AppendLine();
                builder.Append(entry.Severity == ValidationSeverity.Error ? "  ERROR " : "  WARN  ")
                    .Append(entry.Scope).Append(": ").Append(entry.Message);
            }

            return builder.ToString();
        }
    }
}
