using System;

namespace LiteFramework.UI.Mvvm
{
    /// <summary>提供视图可查询和执行的同步命令。</summary>
    public interface IRelayCommand
    {
        event Action CanExecuteChanged;
        bool CanExecute(object parameter = null);
        void Execute(object parameter = null);
        void NotifyCanExecuteChanged();
    }

    /// <summary>在执行条件满足时运行无参操作。</summary>
    public sealed class RelayCommand : IRelayCommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public RelayCommand(Action execute, Func<bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event Action CanExecuteChanged;
        public bool CanExecute() => _canExecute?.Invoke() ?? true;
        public void Execute()
        {
            if (CanExecute()) _execute();
        }

        public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke();
        bool IRelayCommand.CanExecute(object parameter) => CanExecute();
        void IRelayCommand.Execute(object parameter) => Execute();
    }

    /// <summary>在执行条件满足时运行接收强类型参数的操作。</summary>
    public sealed class RelayCommand<T> : IRelayCommand
    {
        private readonly Action<T> _execute;
        private readonly Func<T, bool> _canExecute;

        public RelayCommand(Action<T> execute, Func<T, bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event Action CanExecuteChanged;
        public bool CanExecute(T parameter) => _canExecute?.Invoke(parameter) ?? true;
        public void Execute(T parameter)
        {
            if (CanExecute(parameter)) _execute(parameter);
        }

        public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke();

        bool IRelayCommand.CanExecute(object parameter) =>
            MvvmArgument<T>.TryRead(parameter, out T typed) && CanExecute(typed);

        void IRelayCommand.Execute(object parameter) => Execute(MvvmArgument<T>.Read(parameter));
    }

    internal static class MvvmArgument<T>
    {
        public static bool TryRead(object value, out T result)
        {
            if (value is T typed)
            {
                result = typed;
                return true;
            }

            result = default;
            return value == null && default(T) is null;
        }

        public static T Read(object value)
        {
            if (TryRead(value, out T result)) return result;
            throw new ArgumentException($"参数必须为 {typeof(T).Name}。", nameof(value));
        }
    }
}
