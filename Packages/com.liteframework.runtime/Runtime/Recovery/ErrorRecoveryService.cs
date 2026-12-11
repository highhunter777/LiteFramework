// Responsibility: Runs classified retry, diagnostics and exit policies.
using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;

namespace LiteFramework.Runtime.Recovery
{
    /// <summary>错误恢复执行器：分类 → 动作 → 执行。</summary>
    public sealed class ErrorRecoveryService
    {
        private readonly RecoveryContract _actions;
        private readonly RecoveryPolicy _policy;
        private readonly Func<TimeSpan, CancellationToken, Task> _delay;

        public ErrorRecoveryService(
            RecoveryContract actions = null,
            RecoveryPolicy policy = null,
            Func<TimeSpan, CancellationToken, Task> delay = null)
        {
            _actions = actions;
            _policy = policy ?? new RecoveryPolicy();
            _delay = delay ?? Task.Delay;
        }

        public static ErrorKind Classify(Exception error) => ErrorClassification.Of(error);

        public static RecoveryAction Resolve(ErrorKind kind)
        {
            switch (kind)
            {
                case ErrorKind.Transient:
                case ErrorKind.Recoverable:
                    return RecoveryAction.Retry;
                case ErrorKind.Compatibility:
                    return RecoveryAction.Block;
                case ErrorKind.Security:
                    return RecoveryAction.ExportAndBlock;
                case ErrorKind.Fatal:
                default:
                    return RecoveryAction.ExportAndExit;
            }
        }

        public async Task<RecoveryOutcome> HandleAsync(
            Exception error, string operation, Func<CancellationToken, Task<bool>> retry = null,
            CancellationToken ct = default)
        {
            if (ct.IsCancellationRequested || ErrorClassification.IsCancellation(error))
                return RecoveryOutcome.Of(RecoveryResult.Canceled, ErrorKind.Transient, RecoveryAction.Retry,
                    0, operation, "已取消（取消不是错误）");

            ErrorKind kind = Classify(error);
            RecoveryAction action = Resolve(kind);
            string message = error?.Message ?? "(无异常消息)";

            switch (action)
            {
                case RecoveryAction.Retry:
                    return await RetryAsync(kind, action, operation, message, retry, ct);
                case RecoveryAction.Block:
                    return RecoveryOutcome.Of(RecoveryResult.Blocked, kind, action, 0, operation, message);
                case RecoveryAction.ExportAndBlock:
                    await ExportAsync(kind, operation, message, ct);
                    return RecoveryOutcome.Of(RecoveryResult.Blocked, kind, action, 0, operation, message);
                case RecoveryAction.ExportAndExit:
                default:
                    await ExportAsync(kind, operation, message, ct);
                    await ExitAsync(operation, message, ct);
                    return RecoveryOutcome.Of(RecoveryResult.Fatal, kind, action, 0, operation, message);
            }
        }

        private async Task<RecoveryOutcome> RetryAsync(
            ErrorKind kind, RecoveryAction action, string operation, string message,
            Func<CancellationToken, Task<bool>> retry, CancellationToken ct)
        {
            if (retry == null)
            {
                string detail = message + "（调用点未提供重试委托）";
                if (kind == ErrorKind.Recoverable) detail += await ClearCacheAsync(operation, ct);
                return RecoveryOutcome.Of(RecoveryResult.Blocked, kind, action, 0, operation, detail);
            }

            Exception lastError = null;
            int attempts = 0;
            for (int attempt = 1; attempt <= _policy.MaxAttempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                attempts = attempt;
                try
                {
                    if (await retry(ct))
                        return RecoveryOutcome.Of(RecoveryResult.Recovered, kind, action, attempts, operation, message);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }

                if (attempt < _policy.MaxAttempts)
                    await _delay(_policy.DelayFor(attempt), ct);
            }

            string exhausted = lastError == null ? message : message + " / 末次：" + lastError.Message;
            if (kind == ErrorKind.Recoverable) exhausted += await ClearCacheAsync(operation, ct);
            return RecoveryOutcome.Of(RecoveryResult.Exhausted, kind, action, attempts, operation, exhausted);
        }

        private async Task<string> ClearCacheAsync(string operation, CancellationToken ct)
        {
            if (_actions == null) return "；受控内容缓存未清理（动作端口未注入）";
            try
            {
                bool cleared = await _actions.ClearContentCacheAsync(ct);
                return cleared
                    ? "；已清理受控内容缓存（重启后以内置/重新下载内容启动）"
                    : "；受控内容缓存未清理（见日志）";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return "；受控内容缓存清理失败：" + ex.Message;
            }
        }

        private Task ExportAsync(ErrorKind kind, string operation, string message, CancellationToken ct)
        {
            if (_actions == null) return Task.CompletedTask;
            return _actions.ExportDiagnosticsAsync($"{operation} [{kind}] {message}", ct);
        }

        private Task ExitAsync(string operation, string message, CancellationToken ct)
        {
            if (_actions == null) return Task.CompletedTask;
            return _actions.ExitAsync(ct);
        }
    }
}
