// Responsibility: Provides hierarchical state machine behavior for the LiteFramework core.
namespace LiteFramework.Core.Fsm
{
    /// <summary>
    /// M3.1-HFSM 分层状态节点契约（Training.Core 纯 C#，零 GC）。
    /// 设计说明：
    /// - 树形层级与默认子状态由 HierarchicalStateMachine 在注册时建立，状态自身保持轻量可复用；
    /// - HandleEvent&lt;TEvent&gt;：由当前叶节点自底向上冒泡处理结构体事件，返回 true 表示已消费并停止向上冒泡。
    /// </summary>
    public interface IHState<in TContext>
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
    /// 可选事件冒泡接口：支持接收结构体事件/输入命令（如跳跃、受击、HP归零），实现 0 B GC 事件冒泡。
    /// </summary>
    public interface IHStateEventHandler<in TContext, TEvent> where TEvent : struct
    {
        bool OnEvent(TContext context, in TEvent evt);
    }
}
