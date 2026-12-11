using LiteFramework.Core.Logging;
using UnityEngine;

namespace LiteFramework.Unity.Logging
{
    /// <summary>
    /// 将框架日志按级别写入 Unity 日志。
    /// </summary>
    public sealed class UnityLogSink : ILogSink
    {
        public void Write(in LogEntry entry)
        {
            string message = $"[{entry.Category}] {entry.Message}";
            switch (entry.Level)
            {
                case LogLevel.Warning:
                    Debug.LogWarning(message);
                    break;
                case LogLevel.Error:
                case LogLevel.Fatal:
                    Debug.LogError(message);
                    break;
                default:
                    Debug.Log(message);
                    break;
            }

            if (entry.Exception != null) Debug.LogException(entry.Exception);
        }
    }
}
