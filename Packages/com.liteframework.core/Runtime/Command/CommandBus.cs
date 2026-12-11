using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Command
{
    /// <summary>
    /// 按命令类型分派同步或异步命令。
    /// </summary>
    public sealed class CommandBus : IDisposable
    {
        private readonly Dictionary<Type, Registration> _handlers = new();
        private bool _disposed;

        public IDisposable Register<TCommand>(ICommandHandler<TCommand> handler) where TCommand : ICommand =>
            Register(typeof(TCommand), handler);

        public IDisposable RegisterAsync<TCommand>(IAsyncCommandHandler<TCommand> handler) where TCommand : ICommand =>
            Register(typeof(TCommand), handler);

        public CommandResult Send<TCommand>(in TCommand command) where TCommand : ICommand
        {
            if (GetHandler<TCommand>() is ICommandHandler<TCommand> handler)
                return handler.Execute(in command);
            throw new InvalidOperationException($"The handler for {typeof(TCommand).Name} requires asynchronous dispatch.");
        }

        public ValueTask<CommandResult> SendAsync<TCommand>(in TCommand command, CancellationToken ct = default)
            where TCommand : ICommand
        {
            var handler = GetHandler<TCommand>();
            ct.ThrowIfCancellationRequested();
            return handler is IAsyncCommandHandler<TCommand> asyncHandler
                ? asyncHandler.ExecuteAsync(in command, ct)
                : new ValueTask<CommandResult>(((ICommandHandler<TCommand>)handler).Execute(in command));
        }

        public bool HasHandler<TCommand>() where TCommand : ICommand
        {
            EnsureOpen();
            return _handlers.ContainsKey(typeof(TCommand));
        }

        public void Dispose()
        {
            _disposed = true;
            _handlers.Clear();
        }

        private Registration Register(Type type, object handler)
        {
            EnsureOpen();
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            var registration = new Registration(this, type, handler);
            _handlers.Add(type, registration);
            return registration;
        }

        private object GetHandler<TCommand>()
        {
            EnsureOpen();
            if (!_handlers.TryGetValue(typeof(TCommand), out var registration))
                throw new InvalidOperationException($"No handler is registered for {typeof(TCommand).Name}.");
            return registration.Handler;
        }

        private void EnsureOpen()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(CommandBus));
        }

        /// <summary>
        /// 持有命令处理器的注册，释放时解除注册。
        /// </summary>
        private sealed class Registration : IDisposable
        {
            private CommandBus _owner;
            private readonly Type _type;
            public readonly object Handler;

            public Registration(CommandBus owner, Type type, object handler)
            {
                _owner = owner;
                _type = type;
                Handler = handler;
            }

            public void Dispose()
            {
                _owner?._handlers.Remove(_type);
                _owner = null;
            }
        }
    }
}
