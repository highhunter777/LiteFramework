// Responsibility: Defines command handlers, registration options, and dispatch results.
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Runtime.Command
{
    /// <summary>命令标记接口。</summary>
    public interface ICommand { }

    /// <summary>同步命令处理器：单处理器、可拒绝（返回失败结果而非抛）。</summary>
    public interface ICommandHandler<in TCommand> where TCommand : ICommand
    {
        CommandResult Execute(TCommand command);
    }

    /// <summary>异步命令处理器：RegisterAsync 单独注册。</summary>
    public interface IAsyncCommandHandler<in TCommand> where TCommand : ICommand
    {
        ValueTask<CommandResult> ExecuteAsync(TCommand command, CancellationToken ct);
    }

    /// <summary>命令注册时的权限与发现描述；注册后不再变化。</summary>
    public sealed class CommandOptions
    {
        public bool GmOnly { get; }
        public string Description { get; }

        public CommandOptions(bool gmOnly = false, string description = null)
        {
            GmOnly = gmOnly;
            Description = description;
        }
    }

    public enum CommandReject
    {
        None = 0,
        GmBlocked,
        HandlerRejected,
        HandlerFault,
    }

    public readonly struct CommandResult
    {
        public readonly bool Ok;
        public readonly CommandReject Reason;
        public readonly string Detail;

        public static CommandResult Success(string detail = null)
            => new CommandResult(true, CommandReject.None, detail);

        public static CommandResult Fail(CommandReject reason, string detail = null)
            => new CommandResult(false, reason, detail);

        public CommandResult(bool ok, CommandReject reason, string detail)
        {
            Ok = ok; Reason = reason; Detail = detail;
        }
    }
}
