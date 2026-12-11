// Responsibility: Defines the injectable category-based logging port.
using System;

namespace LiteFramework.Core.Logging
{
    public interface ILogger
    {
        void Write(LogLevel level, string category, string message, Exception exception = null);
    }

}
