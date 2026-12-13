using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Boot;
using LiteFramework.Core.Command;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Flow;
using LiteFramework.Core.Scope;
using LiteFramework.Core.Serialization;
using LiteFramework.Core.Settings;
using LiteFramework.Core.Vfs;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace LiteFramework.Core.Tests
{
    /// <summary>
    /// 验证启动、作用域、资源协调与持久化等运行时服务。
    /// </summary>
    public sealed class RuntimeServiceTests
    {
        [UnityTest]
        public IEnumerator BootRunsStepsInOrderOnTheCallingContext() => RunAsync(BootRunsStepsInOrderOnTheCallingContextAsync);

        private async Task BootRunsStepsInOrderOnTheCallingContextAsync()
        {
            var context = SynchronizationContext.Current;
            int thread = Thread.CurrentThread.ManagedThreadId;
            var steps = new[] { new BootStep("first", async ct => await Task.Delay(1, ct)),
                new BootStep("second", ct =>
                {
                    Assert.That(Thread.CurrentThread.ManagedThreadId, Is.EqualTo(thread));
                    Assert.That(SynchronizationContext.Current, Is.SameAs(context));
                    return default;
                }) };
            var pipeline = new BootPipeline(steps);
            await pipeline.RunAsync();
            Assert.That(pipeline.CompletedSteps, Is.EqualTo(new[] { "first", "second" }));
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            await ThrowsAsync<OperationCanceledException>(async () => await pipeline.RunAsync(ct: cancel.Token));
            Assert.That(pipeline.CompletedSteps, Is.Empty);
        }

        [Test]
        public void BootReportsNormalizedProgressAndExecutesUnweightedSteps()
        {
            var progress = new BootProgress();
            var pipeline = new BootPipeline(new[]
            {
                new BootStep("zero", _ => default, 0),
                new BootStep("first", _ => default, float.MaxValue / 2),
                new BootStep("negative", _ => default, -1),
                new BootStep("second", _ => default, float.MaxValue),
                new BootStep("third", _ => default, float.MaxValue / 2)
            });

            pipeline.RunAsync(progress).GetAwaiter().GetResult();

            Assert.That(progress.Values, Is.EqualTo(new[] { 0f, 0.25f, 0.75f, 1f }));
            Assert.That(pipeline.CompletedSteps, Is.EqualTo(new[] { "zero", "first", "negative", "second", "third" }));
        }

        [Test]
        public void BootReportsCompletionWhenAllStepsAreUnweighted()
        {
            var progress = new BootProgress();
            var pipeline = new BootPipeline(new[] { new BootStep("zero", _ => default, 0) });
            pipeline.RunAsync(progress).GetAwaiter().GetResult();
            Assert.That(progress.Values, Is.EqualTo(new[] { 0f, 1f }));
            Assert.That(pipeline.CompletedSteps, Is.EqualTo(new[] { "zero" }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BootStopsAtFailedOrCanceledStep(bool cancel)
        {
            using var cancellation = new CancellationTokenSource();
            var failure = new InvalidOperationException("启动失败");
            var progress = new BootProgress();
            var pipeline = new BootPipeline(new[]
            {
                new BootStep("first", _ => default),
                new BootStep("interrupt", ct =>
                {
                    if (!cancel) throw failure;
                    cancellation.Cancel();
                    ct.ThrowIfCancellationRequested();
                    return default;
                }),
                new BootStep("remaining", _ => throw new AssertionException("后续步骤不应执行。"))
            });

            if (cancel)
            {
                var error = Assert.Catch<OperationCanceledException>(() =>
                    pipeline.RunAsync(progress, cancellation.Token).GetAwaiter().GetResult());
                Assert.That(error.CancellationToken, Is.EqualTo(cancellation.Token));
            }
            else
                Assert.That(Assert.Throws<InvalidOperationException>(() =>
                    pipeline.RunAsync(progress).GetAwaiter().GetResult()), Is.SameAs(failure));

            Assert.That(progress.Values, Is.EqualTo(new[] { 0f, 1f / 3f }));
            Assert.That(pipeline.CompletedSteps, Is.EqualTo(new[] { "first" }));
        }

        [UnityTest]
        public IEnumerator ShutdownAwaitsInLifoOrderAndFallsBackOnFailure() => RunAsync(async () =>
        {
            var stack = new AsyncShutdownStack();
            var calls = new List<string>();
            stack.Own(new TrackedResource(() => calls.Add("最后")));
            stack.OwnAsync(_ => throw new InvalidOperationException("关闭失败"), () =>
            {
                calls.Add("兜底");
                throw new InvalidOperationException("兜底失败");
            });
            stack.OwnAsync(async _ =>
            {
                calls.Add("开始");
                await Task.Yield();
                Assert.That(stack.IsClosing, Is.True);
                await stack.ShutdownAsync();
                calls.Add("结束");
            }, () => Assert.Fail("成功的异步关闭不应触发兜底。"));

            await stack.ShutdownAsync();
            stack.ForceDispose();

            Assert.That(calls, Is.EqualTo(new[] { "开始", "结束", "兜底", "最后" }));
            Assert.Throws<ObjectDisposedException>(() => stack.Own(() => { }));
        });

        [Test]
        public void ForcedShutdownSkipsAsyncStepsAndIgnoresReentry()
        {
            var stack = new AsyncShutdownStack();
            var calls = new List<string>();
            stack.Own(() => calls.Add("最后"));
            stack.OwnAsync(_ =>
            {
                calls.Add("异步");
                return default;
            }, () =>
            {
                calls.Add("兜底");
                stack.ForceDispose();
            });
            stack.Own(() => throw new InvalidOperationException("释放失败"));

            stack.ForceDispose();
            stack.ForceDispose();
            stack.ShutdownAsync().GetAwaiter().GetResult();

            Assert.That(stack.IsClosing, Is.True);
            Assert.That(calls, Is.EqualTo(new[] { "兜底", "最后" }));
        }

        [UnityTest]
        public IEnumerator ForceDuringAsyncShutdownReleasesPendingAndRemainingFallbacks() => RunAsync(async () =>
        {
            var stack = new AsyncShutdownStack();
            var calls = new List<string>();
            var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            stack.Own(() => calls.Add("最后"));
            stack.OwnAsync(_ => new ValueTask(pending.Task), () => calls.Add("兜底"));

            Task shutdown = stack.ShutdownAsync().AsTask();
            stack.ForceDispose();
            Assert.That(calls, Is.EqualTo(new[] { "兜底", "最后" }));
            pending.SetException(new InvalidOperationException("关闭失败"));
            await shutdown;
            Assert.That(calls, Is.EqualTo(new[] { "兜底", "最后" }));
        });

        [UnityTest]
        public IEnumerator ScopeAwaitsAsyncResourcesInLifoOrderAndAggregatesFailures() => RunAsync(ScopeAwaitsAsyncResourcesInLifoOrderAndAggregatesFailuresAsync);

        private async Task ScopeAwaitsAsyncResourcesInLifoOrderAndAggregatesFailuresAsync()
        {
            var scope = new LifetimeScope("app");
            var calls = new List<string>();
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var shared = new TrackedResource(() => calls.Add("first"));
            scope.Register(shared);
            scope.Register(shared);
            scope.Own(() => throw new InvalidOperationException("cleanup"));
            scope.OwnAsync(async () =>
            {
                Assert.That(scope.Token.IsCancellationRequested, Is.True);
                calls.Add("begin");
                await gate.Task;
                calls.Add("end");
            });
            Assert.That(scope.OwnedCount, Is.EqualTo(3));
            Assert.Throws<InvalidOperationException>(() => scope.Dispose());
            Task disposal = scope.DisposeAsync().AsTask();
            Assert.That(scope.DisposeAsync().AsTask(), Is.SameAs(disposal));
            Assert.That(calls, Is.EqualTo(new[] { "begin" }));
            gate.SetResult(true);
            await disposal;
            Assert.That(calls, Is.EqualTo(new[] { "begin", "end", "first" }));
            Assert.That(scope.DisposeFailures.Count, Is.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() => scope.Own(() => { }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ChildScopeLinksBothCancellationSources(bool cancelParent)
        {
            using var parent = new LifetimeScope("parent");
            using var external = new CancellationTokenSource();
            using var child = parent.CreateChild("child", external.Token);
            if (cancelParent) parent.Cancel();
            else external.Cancel();
            Assert.That(child.Token.IsCancellationRequested, Is.True);
            Assert.That(parent.Token.IsCancellationRequested, Is.EqualTo(cancelParent));
        }

        [Test]
        public void BuilderResolvesOnlyDuringCompositionAndReleasesOnFailure()
        {
            bool released = false;
            IScopeResolver resolver = null;
            var builder = new LifetimeScopeBuilder("composition")
                .Add<TrackedResource>(r => { resolver = r; return new TrackedResource(() => released = true); })
                .Add<object>(r => throw new InvalidOperationException("factory"));
            Assert.Throws<InvalidOperationException>(() => builder.Build());
            Assert.That(released, Is.True);
            Assert.Throws<ObjectDisposedException>(() => resolver.Get<TrackedResource>());
        }

        [UnityTest]
        public IEnumerator FlowAwaitsExitBeforeEnteringAndRejectsOverlappingTransitions() => RunAsync(FlowAwaitsExitBeforeEnteringAndRejectsOverlappingTransitionsAsync);

        private async Task FlowAwaitsExitBeforeEnteringAndRejectsOverlappingTransitionsAsync()
        {
            var calls = new List<string>();
            var exit = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var context = SynchronizationContext.Current;
            var first = new Flow("one", () => calls.Add("enter one"), async ct =>
            {
                calls.Add("exit one");
                await exit.Task;
            });
            var second = new Flow("two", () =>
            {
                Assert.That(SynchronizationContext.Current, Is.SameAs(context));
                calls.Add("enter two");
            });
            var machine = new FlowMachine<string>(new[] { first, second });
            await machine.TransitionAsync("one");
            var pending = machine.TransitionAsync("two").AsTask();
            Assert.That(machine.CurrentId, Is.EqualTo("one"));
            await ThrowsAsync<InvalidOperationException>(async () => await machine.StopAsync());
            exit.SetResult(true);
            await pending;
            Assert.That(machine.CurrentId, Is.EqualTo("two"));
            await machine.StopAsync();
            Assert.That(machine.HasCurrentFlow, Is.False);
            Assert.That(calls, Is.EqualTo(new[] { "enter one", "exit one", "enter two" }));
        }

        [UnityTest]
        public IEnumerator FlowFailureAndCancellationLeaveAnExplicitState() => RunAsync(FlowFailureAndCancellationLeaveAnExplicitStateAsync);

        private async Task FlowFailureAndCancellationLeaveAnExplicitStateAsync()
        {
            using var cancellation = new CancellationTokenSource();
            var first = new Flow("first", () => { }, ct => { cancellation.Cancel(); return default; });
            var second = new Flow("second", () => throw new InvalidOperationException("entry"));
            var machine = new FlowMachine<string>(new[] { first, second });
            await machine.TransitionAsync("first");
            await ThrowsAsync<OperationCanceledException>(async () => await machine.TransitionAsync("second", cancellation.Token));
            Assert.That(machine.HasCurrentFlow, Is.False);
            await ThrowsAsync<InvalidOperationException>(async () => await machine.TransitionAsync("second"));
            Assert.That(machine.HasCurrentFlow, Is.False);
        }

        [UnityTest]
        public IEnumerator SharedLoadPreservesTheOtherWaiterAndReleasesOnLastLease() => RunAsync(SharedLoadPreservesTheOtherWaiterAndReleasesOnLastLeaseAsync);

        private async Task SharedLoadPreservesTheOtherWaiterAndReleasesOnLastLeaseAsync()
        {
            int loads = 0;
            int unloads = 0;
            var completion = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var coordinator = new SharedLoadCoordinator<string, object>((key, ct) =>
            {
                loads++;
                return completion.Task;
            }, (key, asset) => unloads++);
            using var cancellation = new CancellationTokenSource();
            var cancelled = coordinator.AcquireAsync("icon", cancellation.Token).AsTask();
            var remaining = coordinator.AcquireAsync("icon").AsTask();
            cancellation.Cancel();
            await ThrowsAsync<OperationCanceledException>(async () => await cancelled);

            var payload = new object();
            completion.SetResult(payload);
            using var first = await remaining;
            using var second = await coordinator.AcquireAsync("icon");
            Assert.That(loads, Is.EqualTo(1));
            Assert.That(first.Asset, Is.SameAs(payload));
            Assert.That(second.Asset, Is.SameAs(payload));
            first.Dispose();
            Assert.That(unloads, Is.Zero);
            second.Dispose();
            Assert.That(unloads, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator ANewWaiterReusesThePendingLoadAfterAllOtherWaitersCancel() =>
            RunAsync(ANewWaiterReusesThePendingLoadAfterAllOtherWaitersCancelAsync);

        private async Task ANewWaiterReusesThePendingLoadAfterAllOtherWaitersCancelAsync()
        {
            int started = 0;
            int released = 0;
            var loaded = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var coordinator = new SharedLoadCoordinator<string, object>((_, __) =>
            {
                started++;
                return loaded.Task;
            }, (_, __) => released++);
            using var cancellation = new CancellationTokenSource();
            var first = coordinator.AcquireAsync("asset", cancellation.Token).AsTask();
            cancellation.Cancel();
            await ThrowsAsync<OperationCanceledException>(async () => await first);

            var next = coordinator.AcquireAsync("asset").AsTask();
            Assert.That(started, Is.EqualTo(1));
            var payload = new object();
            loaded.SetResult(payload);
            using var lease = await next;
            Assert.That(lease.Asset, Is.SameAs(payload));
            lease.Dispose();
            Assert.That(released, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AbandonedAssetUnloadsOnTheCallingContext() => RunAsync(AbandonedAssetUnloadsOnTheCallingContextAsync);

        private async Task AbandonedAssetUnloadsOnTheCallingContextAsync()
        {
            var context = SynchronizationContext.Current;
            int thread = Thread.CurrentThread.ManagedThreadId;
            var loaded = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            var unloaded = new TaskCompletionSource<(SynchronizationContext, int)>();
            using var coordinator = new SharedLoadCoordinator<int, object>((_, __) => loaded.Task,
                (_, __) => unloaded.TrySetResult((SynchronizationContext.Current, Thread.CurrentThread.ManagedThreadId)));
            using var cancel = new CancellationTokenSource();
            Task waiting = coordinator.AcquireAsync(1, cancel.Token).AsTask();
            cancel.Cancel();
            await ThrowsAsync<OperationCanceledException>(async () => await waiting);
            loaded.SetResult(new object());
            Assert.That(await unloaded.Task, Is.EqualTo((context, thread)));
        }

        [UnityTest]
        public IEnumerator CommandsUseTypedHandlersAndPropagateFailures() => RunAsync(CommandsUseTypedHandlersAndPropagateFailuresAsync);

        private async Task CommandsUseTypedHandlersAndPropagateFailuresAsync()
        {
            using var bus = new CommandBus();
            using var sync = bus.Register(new CommandHandler());
            using var asyncRegistration = bus.RegisterAsync(new AsyncHandler());
            var command = new NumberCommand(4);
            Assert.That(bus.Send(in command).Detail, Is.EqualTo("4"));
            Assert.That((await bus.SendAsync(in command)).Ok, Is.True);
            Assert.That((await bus.SendAsync(new AsyncCommand())).Detail, Is.EqualTo("async"));
            Assert.Throws<InvalidOperationException>(() => bus.Send(new AsyncCommand()));
            Assert.Throws<InvalidOperationException>(() => bus.Send(new NumberCommand(-1)));
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            Assert.Throws<OperationCanceledException>(() => bus.SendAsync(new AsyncCommand(), cancel.Token));
            sync.Dispose();
            Assert.That(bus.HasHandler<NumberCommand>(), Is.False);
            Assert.Throws<InvalidOperationException>(() => bus.Send(in command));
            bus.Dispose();
            Assert.Throws<ObjectDisposedException>(() => bus.Send(in command));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LocalVfsReplacesExistingFileWhenPlatformDoesNotSupportReplace(bool platformSpecific)
        {
            string root = TestDirectory();
            int attempts = 0;
            using var files = new LocalVirtualFileSystem(new PathProvider(root), null, (_, _, _) =>
            {
                attempts++;
                throw platformSpecific ? new PlatformNotSupportedException() : new NotSupportedException();
            });
            try
            {
                files.WriteText("nested/data.txt", "初始内容");
                files.WriteText("nested/data.txt", "完整的替换内容");

                Assert.That(attempts, Is.EqualTo(1));
                Assert.That(files.ReadText("nested/data.txt"), Is.EqualTo("完整的替换内容"));
                Assert.That(files.EnumerateFiles("nested"), Is.EqualTo(new[] { "nested/data.txt" }));
            }
            finally { Directory.Delete(root, true); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LocalVfsWrapsReplaceIoErrorsWithoutDeletingTheTarget(bool accessDenied)
        {
            string root = TestDirectory();
            Exception failure = accessDenied ? (Exception)new UnauthorizedAccessException() : new IOException();
            using var files = new LocalVirtualFileSystem(new PathProvider(root), null, (_, _, _) => throw failure);
            try
            {
                files.WriteText("data.txt", "原有内容");
                var error = Assert.Throws<LiteException>(() => files.WriteText("data.txt", "新内容"));

                Assert.That(error.Code, Is.EqualTo(VfsErrorCodes.IoFailure));
                Assert.That(error.InnerException, Is.SameAs(failure));
                Assert.That(files.ReadText("data.txt"), Is.EqualTo("原有内容"));
            }
            finally { Directory.Delete(root, true); }
        }

        [UnityTest]
        public IEnumerator SettingReadsAreCachedAndAsyncLoadNotifiesOnCallerContext() => RunAsync(SettingReadsAreCachedAndAsyncLoadNotifiesOnCallerContextAsync);

        private async Task SettingReadsAreCachedAndAsyncLoadNotifiesOnCallerContextAsync()
        {
            string root = TestDirectory();
            try
            {
                using var files = new LocalVirtualFileSystem(new PathProvider(root));
                var serializer = new TestSerializer();
                using var settings = new SettingService(files, serializer);
                var setting = settings.Get("volume", 5);
                settings.SaveIfDirty();
                Assert.That(files.FileExists("settings.json"), Is.False);
                settings.Save();
                Assert.That(files.FileExists("settings.json"), Is.True);
                setting.Value = 8;
                await settings.SaveIfDirtyAsync();
                Assert.That(settings.IsDirty, Is.False);
                files.WriteJson(serializer, "settings.json", new Dictionary<string, string> { ["volume"] = "12" });
                var context = SynchronizationContext.Current;
                int thread = Thread.CurrentThread.ManagedThreadId;
                var observed = new List<(int, SynchronizationContext, int)>();
                setting.Changed += value => observed.Add((value, SynchronizationContext.Current, Thread.CurrentThread.ManagedThreadId));
                await settings.LoadAsync();
                Assert.That(observed, Is.EqualTo(new[] { (12, context, thread) }));
                int reads = serializer.IntReads;
                Assert.That(setting.Value, Is.EqualTo(12));
                Assert.That(setting.Value, Is.EqualTo(12));
                Assert.That(serializer.IntReads, Is.EqualTo(reads));
                files.WriteJson(serializer, "settings.json", new Dictionary<string, string> { ["volume"] = "invalid" });
                settings.Load();
                Assert.That(setting.Value, Is.EqualTo(5));
                Assert.That(files.AvailableBytes, Is.GreaterThanOrEqualTo(-1));
                settings.Dispose();
                Assert.Throws<ObjectDisposedException>(() => settings.Save());
                Assert.Throws<ObjectDisposedException>(() => _ = setting.Value);
            }
            finally { Directory.Delete(root, true); }
        }

        [UnityTest]
        public IEnumerator ClosingSettingsWithPendingIoDoesNotDisposeSemaphorePrematurely() => RunAsync(ClosingSettingsWithPendingIoDoesNotDisposeSemaphorePrematurelyAsync);

        private async Task ClosingSettingsWithPendingIoDoesNotDisposeSemaphorePrematurelyAsync()
        {
            string root = TestDirectory();
            try
            {
                using var files = new ControlledFileSystem(root);
                var serializer = new TestSerializer();
                using var settings = new SettingService(files, serializer);
                Task reading = settings.LoadAsync();
                Assert.Throws<InvalidOperationException>(() => settings.Save());
                Task queued = settings.SaveAsync();
                settings.Dispose();
                files.ReadCompletion.SetResult(string.Empty);
                await ThrowsAsync<ObjectDisposedException>(async () => await reading);
                await ThrowsAsync<ObjectDisposedException>(async () => await queued);
            }
            finally { Directory.Delete(root, true); }
        }

        private static IEnumerator RunAsync(Func<Task> action)
        {
            Task task = action();
            var timer = Stopwatch.StartNew();
            while (!task.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(10)) yield return null;
            Assert.That(task.IsCompleted, Is.True, "The operation did not complete.");
            task.GetAwaiter().GetResult();
        }

        private static async Task ThrowsAsync<TException>(Func<Task> action) where TException : Exception
        {
            Exception failure = null;
            try { await action(); }
            catch (Exception error) { failure = error; }
            Assert.That(failure, Is.InstanceOf<TException>());
        }

        private static string TestDirectory() => Path.Combine(Directory.GetCurrentDirectory(), "Artifacts",
            "LiteFrameworkTests", Guid.NewGuid().ToString("N"));

        /// <summary>
        /// 使用测试委托执行启动步骤。
        /// </summary>
        private sealed class BootStep : IBootStep
        {
            private readonly Func<CancellationToken, ValueTask> _execute;
            public BootStep(string name, Func<CancellationToken, ValueTask> execute, float weight = 1f)
            {
                Name = name;
                Weight = weight;
                _execute = execute;
            }
            public string Name { get; }
            public float Weight { get; }
            public ValueTask ExecuteAsync(CancellationToken ct = default) => _execute(ct);
        }

        private sealed class BootProgress : IProgress<float>
        {
            public readonly List<float> Values = new();
            public void Report(float value) => Values.Add(value);
        }

        /// <summary>
        /// 通过回调记录资源是否已释放。
        /// </summary>
        private sealed class TrackedResource : IDisposable
        {
            private readonly Action _dispose;
            public TrackedResource(Action dispose) => _dispose = dispose;
            public void Dispose() => _dispose();
        }

        /// <summary>
        /// 用回调记录流程进入与退出。
        /// </summary>
        private sealed class Flow : IFlow<string>
        {
            private readonly Action _enter;
            private readonly Func<CancellationToken, ValueTask> _exit;
            public Flow(string id, Action enter, Func<CancellationToken, ValueTask> exit = null)
            { Id = id; _enter = enter; _exit = exit; }
            public string Id { get; }
            public ValueTask OnEnterAsync(CancellationToken ct) { _enter(); return default; }
            public ValueTask OnExitAsync(CancellationToken ct) => _exit?.Invoke(ct) ?? default;
        }

        /// <summary>
        /// 携带整数输入以测试同步命令。
        /// </summary>
        private readonly struct NumberCommand : ICommand
        {
            public NumberCommand(int value) => Value = value;
            public int Value { get; }
        }

        /// <summary>
        /// 标记供异步处理器执行的测试命令。
        /// </summary>
        private readonly struct AsyncCommand : ICommand { }

        /// <summary>
        /// 按整数输入返回成功或失败的测试结果。
        /// </summary>
        private sealed class CommandHandler : ICommandHandler<NumberCommand>
        {
            public CommandResult Execute(in NumberCommand command) => command.Value >= 0
                ? CommandResult.Success(command.Value.ToString())
                : throw new InvalidOperationException("Invalid number");
        }

        /// <summary>
        /// 提供异步命令测试所需的处理结果。
        /// </summary>
        private sealed class AsyncHandler : IAsyncCommandHandler<AsyncCommand>
        {
            public ValueTask<CommandResult> ExecuteAsync(in AsyncCommand command, CancellationToken ct) =>
                new ValueTask<CommandResult>(CommandResult.Success("async"));
        }

        /// <summary>
        /// 提供测试所用的文件系统根目录。
        /// </summary>
        private sealed class PathProvider : IPathProvider
        {
            public PathProvider(string path) => RootPath = path;
            public string RootPath { get; }
        }

        /// <summary>
        /// 提供测试所需的文本转换并记录读取次数。
        /// </summary>
        private sealed class TestSerializer : ITextSerializer
        {
            public int IntReads { get; private set; }

            public string Serialize<T>(T value)
            {
                if (value is int number) return number.ToString();
                var lines = new List<string>();
                foreach (var pair in (Dictionary<string, string>)(object)value)
                    lines.Add(pair.Key + "=" + pair.Value);
                return string.Join("\n", lines);
            }

            public T Deserialize<T>(string text)
            {
                if (typeof(T) == typeof(int))
                {
                    IntReads++;
                    return (T)(object)int.Parse(text);
                }
                var result = new Dictionary<string, string>();
                foreach (string line in text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] parts = line.Split('=');
                    result.Add(parts[0], parts[1]);
                }
                return (T)(object)result;
            }
        }

        /// <summary>
        /// 用可控的异步时序模拟文件系统访问。
        /// </summary>
        private sealed class ControlledFileSystem : IVirtualFileSystem, IDisposable
        {
            private readonly LocalVirtualFileSystem _files;
            public readonly TaskCompletionSource<string> ReadCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public ControlledFileSystem(string root) => _files = new LocalVirtualFileSystem(new PathProvider(root));
            public ValueTask<string> ReadTextAsync(string path, CancellationToken ct = default) => new ValueTask<string>(ReadCompletion.Task);
            public bool FileExists(string path) => _files.FileExists(path);
            public byte[] ReadBytes(string path) => _files.ReadBytes(path);
            public void WriteBytes(string path, byte[] bytes) => _files.WriteBytes(path, bytes);
            public string ReadText(string path) => _files.ReadText(path);
            public void WriteText(string path, string text) => _files.WriteText(path, text);
            public ValueTask<byte[]> ReadBytesAsync(string path, CancellationToken ct = default) => _files.ReadBytesAsync(path, ct);
            public Task WriteBytesAsync(string path, byte[] bytes, CancellationToken ct = default) => _files.WriteBytesAsync(path, bytes, ct);
            public Task WriteTextAsync(string path, string text, CancellationToken ct = default) => _files.WriteTextAsync(path, text, ct);
            public IReadOnlyList<string> EnumerateFiles(string path, string searchPattern = "*") => _files.EnumerateFiles(path, searchPattern);
            public bool DeleteFile(string path) => _files.DeleteFile(path);
            public void CreateDirectory(string path) => _files.CreateDirectory(path);
            public bool DirectoryExists(string path) => _files.DirectoryExists(path);
            public bool DeleteDirectory(string path, bool recursive = false) => _files.DeleteDirectory(path, recursive);
            public void Dispose() => _files.Dispose();
        }
    }
}
