using System;

namespace LiteFramework.Core.Errors
{
    /// <summary>
    /// 携带框架错误分类与错误码的异常。
    /// </summary>
    public class LiteException : Exception
    {
        public LiteException(ErrorCode code, string message, Exception innerException = null, ErrorKind kind = ErrorKind.Unknown)
            : base(message, innerException)
        {
            if (string.IsNullOrWhiteSpace(code.Value)) throw new ArgumentException("An error code is required.", nameof(code));
            Code = code;
            Kind = kind;
        }

        public ErrorCode Code { get; }
        public ErrorKind Kind { get; }

        public override string ToString() => $"[{Code}] {base.ToString()}";
    }
}
