// Responsibility: Dispatches registered commands with disposable registrations and permission checks.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Logging;

namespace LiteFramework.Runtime.Command
{
    /// <summary>轻量命令总线：同步/异步单处理器派发 + GM 权限门（无队列/无撤销栈/无审计环）。</summary>
    public sealed class CommandBus : IDisposable
    {
        private readonly Dictionary<Type, Registration> _handlers = new Dictionary<Type, Registration>(16);
        private readonly bool _gmEnabled;
        private long _registeredSeq;
        private bool _disposed;

        public CommandBus(bool gmEnabled = true)
        {
            _gmEnabled = gmEnabled;
        }

        public IDisposable Register<TCommand>(ICommandHandler<TCommand> handler,
            CommandOptions options = null) where TCommand : ICommand
        {
            ThrowIfDisposed();
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            return RegisterCore(typeof(TCommand), options, execute: command => handler.Execute((TCommand)command));
        }

        public IDisposable RegisterAsync<TCommand>(IAsyncCommandHandler<TCommand> handler,
            CommandOptions options = null) where TCommand : ICommand
        {
            ThrowIfDisposed();
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            return RegisterCore(typeof(TCommand), options,
                executeAsync: (command, ct) => handler.ExecuteAsync((TCommand)command, ct));
        }

        public bool HasHandler<TCommand>() where TCommand : ICommand
        {
            ThrowIfDisposed();
            return _handlers.ContainsKey(typeof(TCommand));
        }

        public CommandResult Send(ICommand command)
        {
            Registration registration = Resolve(command, asynchronous: false);
            if (registration.GmOnly && !_gmEnabled)
                return CommandResult.Fail(CommandReject.GmBlocked, "GM 命令在当前环境已禁用");

            try
            {
                return registration.Execute(command);
            }
            catch (Exception failure)
            {
                Log.For("Command").Error(registration.Type.Name, failure);
                return CommandResult.Fail(CommandReject.HandlerFault, failure.Message);
            }
        }

        public async ValueTask<CommandResult> SendAsync(ICommand command, CancellationToken ct = default)
        {
            Registration registration = Resolve(command, asynchronous: true);
            if (registration.GmOnly && !_gmEnabled)
                return CommandResult.Fail(CommandReject.GmBlocked, "GM 命令在当前环境已禁用");

            try
            {
                ct.ThrowIfCancellationRequested();
                return await registration.ExecuteAsync(command, ct);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                Log.For("Command").Error(registration.Type.Name, failure);
                return CommandResult.Fail(CommandReject.HandlerFault, failure.Message);
            }
        }

        public IReadOnlyList<CommandInfo> GetRegisteredInfos()
        {
            ThrowIfDisposed();
            var list = new List<CommandInfo>(_handlers.Count);
            foreach (Registration r in _handlers.Values)
                list.Add(new CommandInfo(r.Type, r.GmOnly, r.Description, r.ExecuteAsync != null, r.RegisteredAt));
            return list;
        }

        private Registration RegisterCore(Type type, CommandOptions options,
            Func<ICommand, CommandResult> execute = null,
            Func<ICommand, CancellationToken, ValueTask<CommandResult>> executeAsync = null)
        {
            if (_handlers.ContainsKey(type))
                throw new InvalidOperationException($"命令 {type.Name} 已有处理器；替换前须注销原注册");
            var registration = new Registration(this, type, options, _registeredSeq++, execute, executeAsync);
            _handlers.Add(type, registration);
            return registration;
        }

        private Registration Resolve(ICommand command, bool asynchronous)
        {
            ThrowIfDisposed();
            if (command == null) throw new ArgumentNullException(nameof(command));
            Type type = command.GetType();
            if (!_handlers.TryGetValue(type, out Registration registration))
                throw new InvalidOperationException($"命令 {type.Name} 未注册处理器");
            if (asynchronous ? registration.ExecuteAsync == null : registration.Execute == null)
                throw new InvalidOperationException($"命令 {type.Name} 的处理器形态与调用不匹配");
            return registration;
        }

        public void Dispose()
        {
            _disposed = true;
            _handlers.Clear();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(CommandBus));
        }

        private sealed class Registration : IDisposable
        {
            private CommandBus _owner;
            public readonly Type Type;
            public readonly bool GmOnly;
            public readonly string Description;
            public readonly long RegisteredAt;
            public readonly Func<ICommand, CommandResult> Execute;
            public readonly Func<ICommand, CancellationToken, ValueTask<CommandResult>> ExecuteAsync;

            public Registration(CommandBus owner, Type type, CommandOptions options, long registeredAt,
                Func<ICommand, CommandResult> execute,
                Func<ICommand, CancellationToken, ValueTask<CommandResult>> executeAsync)
            {
                _owner = owner;
                Type = type;
                GmOnly = options != null && options.GmOnly;
                Description = options?.Description;
                RegisteredAt = registeredAt;
                Execute = execute;
                ExecuteAsync = executeAsync;
            }

            public void Dispose()
            {
                CommandBus owner = _owner;
                if (owner == null) return;
                _owner = null;
                if (owner._handlers.TryGetValue(Type, out Registration current) && ReferenceEquals(current, this))
                    owner._handlers.Remove(Type);
            }
        }
    }

    public readonly struct CommandInfo
    {
        public readonly Type CommandType;
        public readonly bool GmOnly;
        public readonly string Description;
        public readonly bool IsAsync;
        public readonly long RegisteredAt;

        public CommandInfo(Type commandType, bool gmOnly, string description, bool isAsync, long registeredAt)
        {
            CommandType = commandType;
            GmOnly = gmOnly;
            Description = description;
            IsAsync = isAsync;
            RegisteredAt = registeredAt;
        }
    }
}
