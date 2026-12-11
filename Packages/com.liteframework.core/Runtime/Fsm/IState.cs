// Responsibility: Provides hierarchical state machine behavior for the LiteFramework core.
namespace LiteFramework.Core.Fsm
{
    /// <summary>
    /// M3.1 纯 C# 状态节点契约（Training.Core，严禁依赖 UnityEngine）。
    /// 设计对照：
    /// - Priority：打断优先级（数值越大优先级越高；如 Idle=0, Move=10, Attack=20, Reload=25, HitStun=50, Dead=100）；
    /// - IsTerminal：终态标记（如 Dead 为 true 时，一旦进入永久不可逆转退出）；
    /// - CanEnter / CanExit：转换守卫条件（Guard），替代散落的 bool 组合判断。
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
}
