using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.UI.Mvvm
{
    /// <summary>提供可等待的命令及运行状态与执行条件通知。</summary>
    public interface IAsyncRelayCommand
    {
        event Action CanExecuteChanged;
        bool IsRunning { get; }
        bool CanExecute(object parameter = null);
        Task ExecuteAsync(object parameter = null, CancellationToken ct = default);
        void NotifyCanExecuteChanged();
    }

    /// <summary>运行无参异步操作，并在操作完成前禁止重复执行。</summary>
    public sealed class AsyncRelayCommand : IAsyncRelayCommand
    {
        private readonly AsyncRelayCommand<bool> _command;

        public AsyncRelayCommand(Func<CancellationToken, Task> execute, Func<bool> canExecute = null,
            Action<Exception> onException = null)
        {
            if (execute == null) throw new ArgumentNullException(nameof(execute));
            _command = new AsyncRelayCommand<bool>((_, ct) => execute(ct),
                canExecute == null ? (Func<bool, bool>)null : _ => canExecute(), onException);
        }

        public event Action CanExecuteChanged
        {
            add => _command.CanExecuteChanged += value;
            remove => _command.CanExecuteChanged -= value;
        }

        public bool IsRunning => _command.IsRunning;
        public bool CanExecute() => _command.CanExecute(false);
        public Task ExecuteAsync(CancellationToken ct = default) => _command.ExecuteAsync(false, ct);
        public void NotifyCanExecuteChanged() => _command.NotifyCanExecuteChanged();
        bool IAsyncRelayCommand.CanExecute(object parameter) => CanExecute();
        Task IAsyncRelayCommand.ExecuteAsync(object parameter, CancellationToken ct) => ExecuteAsync(ct);
    }

    /// <summary>运行接收强类型参数的异步操作，并按配置路由执行异常。</summary>
    public sealed class AsyncRelayCommand<T> : IAsyncRelayCommand
    {
        private readonly Func<T, CancellationToken, Task> _execute;
        private readonly Func<T, bool> _canExecute;
        private readonly Action<Exception> _onException;
        private int _running;

        public AsyncRelayCommand(Func<T, CancellationToken, Task> execute, Func<T, bool> canExecute = null,
            Action<Exception> onException = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
            _onException = onException;
        }

        public event Action CanExecuteChanged;
        public bool IsRunning => Volatile.Read(ref _running) != 0;
        public bool CanExecute(T parameter) => !IsRunning && (_canExecute?.Invoke(parameter) ?? true);

        public async Task ExecuteAsync(T parameter, CancellationToken ct = default)
        {
            if (!CanExecute(parameter) || Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;
            try
            {
                NotifyCanExecuteChanged();
                ct.ThrowIfCancellationRequested();
                try { await _execute(parameter, ct); }
                catch (Exception error) when (_onException != null && !(error is OperationCanceledException))
                {
                    _onException(error);
                }
            }
            finally
            {
                Volatile.Write(ref _running, 0);
                NotifyCanExecuteChanged();
            }
        }

        public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke();

        bool IAsyncRelayCommand.CanExecute(object parameter) =>
            MvvmArgument<T>.TryRead(parameter, out T typed) && CanExecute(typed);

        Task IAsyncRelayCommand.ExecuteAsync(object parameter, CancellationToken ct) =>
            ExecuteAsync(MvvmArgument<T>.Read(parameter), ct);
    }
}
