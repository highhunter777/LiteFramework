using System;

namespace LiteFramework.Core.Logging
{
    /// <summary>
    /// 定义日志的严重级别。
    /// </summary>
    public enum LogLevel { Trace, Debug, Info, Warning, Error, Fatal }

    /// <summary>
    /// 按级别判断是否记录并写入日志。
    /// </summary>
    public interface ILogger
    {
        bool IsEnabled(LogLevel level);
        void Write(LogLevel level, string message, Exception exception = null);
    }

    /// <summary>
    /// 按类别提供日志记录器。
    /// </summary>
    public interface ILoggerFactory
    {
        ILogger CreateLogger(string category);
    }
}
