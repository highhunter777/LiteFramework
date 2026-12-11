using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace LiteFramework.UI.Mvvm.Tests
{
    /// <summary>验证绑定域、响应式属性、集合通知和视图命令。</summary>
    public sealed class BindingAndCommandTests
    {
        [Test]
        public void ScopeReleasesInReverseOrderEvenWhenAReleaseThrows()
        {
            var calls = new List<int>();
            var scope = new BindingScope();
            scope.Add(Record, calls, 1);
            scope.Add(new ReleaseAction(() =>
            {
                calls.Add(2);
                scope.Dispose();
                throw new InvalidOperationException("解绑失败。");
            }));
            scope.Add(Record, calls, 3);

            AggregateException error = Assert.Throws<AggregateException>(scope.Dispose);
            Assert.That(error.InnerExceptions, Has.Count.EqualTo(1));
            Assert.That(calls, Is.EqualTo(new[] { 3, 2, 1 }));
            Assert.That(scope.Count, Is.Zero);
            scope.Dispose();
            Assert.Throws<ObjectDisposedException>(() => scope.Add(Record, calls, 4));

            static void Record(object target, object value) => ((List<int>)target).Add((int)value);
        }

        [Test]
        public void PropertySkipsUnboundListenersDuringNestedDispatch()
        {
            var property = new BindableProperty<int>();
            IReadOnlyBindable<int> readOnly = property.AsReadOnly();
            using var scope = new BindingScope();
            var seen = new List<int>();
            readOnly.Bind(value =>
            {
                if (value != 1) return;
                scope.Dispose();
                property.Value = 2;
            }, invokeImmediately: false);
            readOnly.Bind(value => Assert.Fail("已解绑的监听器不应收到通知。"), scope, false);
            readOnly.Bind(seen.Add);
            property.Value = 1;
            property.Value = 2;
            property.Value = 3;

            Assert.That(seen, Is.EqualTo(new[] { 0, 2, 3 }));
            Assert.That(readOnly.Value, Is.EqualTo(3));
        }

        [Test]
        public void OldScopeDoesNotReleaseANewRegistrationOfTheSameListener()
        {
            var property = new BindableProperty<int>();
            using var scope = new BindingScope();
            int seen = 0;
            Action<int> listener = value => seen = value;
            property.Bind(listener, scope);
            property.Unbind(listener);
            property.Bind(listener);
            scope.Dispose();
            property.Value = 5;
            Assert.That(seen, Is.EqualTo(5));
        }

        [Test]
        public void ObservableListPublishesAllMutationKinds()
        {
            var list = new ObservableList<string>();
            var changes = new List<ListChangeEvent<string>>();
            list.Changed += changes.Add;

            list.Add("甲");
            list.Insert(0, "乙");
            list.Replace(1, "丙");
            list.RemoveAt(0);
            list.Clear();
            list.Reset(new[] { "丁", "戊" });

            Assert.That(changes.ConvertAll(change => change.Kind), Is.EqualTo(new[]
            {
                ListChangeKind.Add, ListChangeKind.Insert, ListChangeKind.Replace,
                ListChangeKind.RemoveAt, ListChangeKind.Clear, ListChangeKind.Reset
            }));
            Assert.That(changes[2].Index, Is.EqualTo(1));
            Assert.That(changes[2].OldValue, Is.EqualTo("甲"));
            Assert.That(changes[2].NewValue, Is.EqualTo("丙"));
            Assert.That(changes[3].OldValue, Is.EqualTo("乙"));
            Assert.That(list, Is.EqualTo(new[] { "丁", "戊" }));
        }

        [Test]
        public void RelayCommandChecksParametersAndExecutionConditions()
        {
            int executed = 0;
            int notifications = 0;
            IRelayCommand command = new RelayCommand<int>(value => executed += value, value => value > 0);
            command.CanExecuteChanged += () => notifications++;
            Assert.That(command.CanExecute("错误类型"), Is.False);
            Assert.Throws<ArgumentException>(() => command.Execute("错误类型"));
            command.Execute(-1);
            command.Execute(3);
            command.NotifyCanExecuteChanged();

            bool enabled = false;
            IRelayCommand parameterless = new RelayCommand(() => executed++, () => enabled);
            parameterless.Execute();
            enabled = true;
            parameterless.Execute();

            Assert.That(executed, Is.EqualTo(4));
            Assert.That(notifications, Is.EqualTo(1));
        }

        [Test]
        public void AsyncCommandPreventsReentryAndNotifiesBothStateChanges() =>
            Task.Run(VerifyReentryAsync).GetAwaiter().GetResult();

        private static async Task VerifyReentryAsync()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var states = new List<bool>();
            int executions = 0;
            IAsyncRelayCommand command = new AsyncRelayCommand<int>(async (value, ct) =>
            {
                executions += value;
                await gate.Task;
            }, value => value > 0);
            command.CanExecuteChanged += () => states.Add(command.IsRunning);

            Assert.That(command.CanExecute(0), Is.False);
            Task first = command.ExecuteAsync(4);
            Assert.That(command.IsRunning, Is.True);
            Assert.That(command.CanExecute(4), Is.False);
            await command.ExecuteAsync(4);
            gate.SetResult(true);
            await first;

            Assert.That(executions, Is.EqualTo(4));
            Assert.That(states, Is.EqualTo(new[] { true, false }));
            Assert.That(command.CanExecute(4), Is.True);
        }

        [Test]
        public void AsyncCommandRoutesFailuresOnlyWhenHandlerIsConfigured()
        {
            var expected = new InvalidOperationException("执行失败。");
            Exception routed = null;
            var handled = new AsyncRelayCommand(_ => Task.FromException(expected), onException: error => routed = error);
            handled.ExecuteAsync().GetAwaiter().GetResult();
            Assert.That(routed, Is.SameAs(expected));
            Assert.That(handled.IsRunning, Is.False);

            var unhandled = new AsyncRelayCommand(_ => Task.FromException(expected));
            Assert.That(Assert.Throws<InvalidOperationException>(() => unhandled.ExecuteAsync().GetAwaiter().GetResult()), Is.SameAs(expected));
            Assert.That(unhandled.IsRunning, Is.False);

            using var source = new CancellationTokenSource();
            source.Cancel();
            Assert.Catch<OperationCanceledException>(() => handled.ExecuteAsync(source.Token).GetAwaiter().GetResult());
            Assert.That(routed, Is.SameAs(expected));
            Assert.That(handled.IsRunning, Is.False);
        }

        private sealed class ReleaseAction : IDisposable
        {
            private readonly Action _release;

            public ReleaseAction(Action release) => _release = release;
            public void Dispose() => _release();
        }
    }
}
