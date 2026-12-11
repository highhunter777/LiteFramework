namespace LiteFramework.Core.Fsm
{
    /// <summary>
    /// 定义状态标识和状态进入、更新与退出回调。
    /// </summary>
    public interface IState<in TContext>
    {
        StateId Id { get; }
        int Priority { get; }
        bool IsTerminal { get; }
        bool CanEnter(TContext context);
        bool CanExit(TContext context);
        void OnEnter(TContext context);
        void OnTick(TContext context, float fixedDt);
        void OnExit(TContext context);
    }

    /// <summary>
    /// 处理指定类型的状态事件并报告是否已消费。
    /// </summary>
    public interface IStateEventHandler<in TContext, TEvent> where TEvent : struct
    {
        bool OnEvent(TContext context, in TEvent message);
    }
}
