using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Command
{
    /// <summary>
    /// 标记可由命令总线分派的命令。
    /// </summary>
    public interface ICommand { }

    /// <summary>
    /// 同步处理指定类型的命令。
    /// </summary>
    public interface ICommandHandler<TCommand> where TCommand : ICommand
    {
        CommandResult Execute(in TCommand command);
    }

    /// <summary>
    /// 以可取消的异步方式处理指定类型的命令。
    /// </summary>
    public interface IAsyncCommandHandler<TCommand> where TCommand : ICommand
    {
        ValueTask<CommandResult> ExecuteAsync(in TCommand command, CancellationToken ct);
    }

    /// <summary>
    /// 记录命令执行是否成功及其说明。
    /// </summary>
    public readonly struct CommandResult
    {
        private CommandResult(bool ok, string detail)
        {
            Ok = ok;
            Detail = detail;
        }

        public bool Ok { get; }
        public string Detail { get; }
        public static CommandResult Success(string detail = null) => new CommandResult(true, detail);
        public static CommandResult Fail(string detail) => new CommandResult(false, detail);
    }
}
