// Responsibility: Defines recovery classification, policies, outcomes and host callbacks.
using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;

namespace LiteFramework.Runtime.Recovery
{
    public interface RecoveryContract
    {
        Task<string> ExportDiagnosticsAsync(string reason, CancellationToken ct);
        Task ExitAsync(CancellationToken ct);
        Task<bool> ClearContentCacheAsync(CancellationToken ct);
    }

    public sealed class RecoveryPolicy
    {
        public RecoveryPolicy(
            int maxAttempts = 3,
            TimeSpan? initialDelay = null,
            TimeSpan? maxDelay = null,
            double backoffFactor = 2.0)
        {
            if (maxAttempts < 1) throw new ArgumentOutOfRangeException(nameof(maxAttempts), "至少 1 次尝试");
            if (backoffFactor < 1.0) throw new ArgumentOutOfRangeException(nameof(backoffFactor), "退避系数不得小于 1");
            TimeSpan initial = initialDelay ?? TimeSpan.FromMilliseconds(200);
            TimeSpan max = maxDelay ?? TimeSpan.FromSeconds(2);
            if (initial <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(initialDelay), "初始退避必须为正");
            if (max < initial) throw new ArgumentOutOfRangeException(nameof(maxDelay), "封顶不得小于初始退避");

            MaxAttempts = maxAttempts;
            InitialDelay = initial;
            MaxDelay = max;
            BackoffFactor = backoffFactor;
        }

        public int MaxAttempts { get; }
        public TimeSpan InitialDelay { get; }
        public TimeSpan MaxDelay { get; }
        public double BackoffFactor { get; }

        public TimeSpan DelayFor(int attempt)
        {
            if (attempt < 1) throw new ArgumentOutOfRangeException(nameof(attempt));
            double ms = InitialDelay.TotalMilliseconds * Math.Pow(BackoffFactor, attempt - 1);
            if (ms > MaxDelay.TotalMilliseconds) ms = MaxDelay.TotalMilliseconds;
            return TimeSpan.FromMilliseconds(ms);
        }
    }

    public enum RecoveryAction
    {
        Retry = 0,
        Block = 1,
        ExportAndBlock = 2,
        ExportAndExit = 3,
    }

    public enum RecoveryResult
    {
        Recovered = 0,
        Exhausted = 1,
        Blocked = 2,
        Fatal = 3,
        Canceled = 4,
    }

    public sealed class RecoveryOutcome
    {
        public RecoveryResult Result { get; private set; }
        public ErrorKind Kind { get; private set; }
        public RecoveryAction Action { get; private set; }
        public int Attempts { get; private set; }
        public string Operation { get; private set; }
        public string Message { get; private set; }

        public bool Recovered => Result == RecoveryResult.Recovered;
        public bool Blocked => Result == RecoveryResult.Blocked || Result == RecoveryResult.Exhausted;

        internal static RecoveryOutcome Of(
            RecoveryResult result, ErrorKind kind, RecoveryAction action, int attempts, string operation, string message)
            => new RecoveryOutcome
            {
                Result = result,
                Kind = kind,
                Action = action,
                Attempts = attempts,
                Operation = operation,
                Message = message,
            };
    }
}
