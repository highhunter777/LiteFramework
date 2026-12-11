using System;
using LiteFramework.Core.Clock;

namespace LiteFramework.Core.Threading
{
    /// <summary>
    /// 接收待在主线程执行的工作并按帧处理队列。
    /// </summary>
    public interface IMainThreadDispatcher : ITickable
    {
        bool IsMainThread { get; }
        void Post(Action action);
        void Post<TState>(Action<TState> action, TState state);
    }
}
