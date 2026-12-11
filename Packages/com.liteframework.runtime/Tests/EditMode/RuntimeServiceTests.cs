// Responsibility: Verifies runtime service ordering, disposal, and concurrent load sharing.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Contracts.Serialization;
using LiteFramework.Contracts.Settings;
using LiteFramework.Contracts.Vfs;
using LiteFramework.Runtime.Asset;
using LiteFramework.Runtime.Boot;
using LiteFramework.Runtime.Command;
using LiteFramework.Runtime.Presentation;
using LiteFramework.Runtime.Recovery;
using LiteFramework.Runtime.Settings;
using LiteFramework.Runtime.Vfs;
using LiteFramework.Core.Event;
using NUnit.Framework;

namespace LiteFramework.Runtime.Tests
{
    public sealed class RuntimeServiceTests
    {
        [Test]
        public void BootRunsStepsInOrderAndShutdownCloses()
        {
            var order = new List<int>();
            new BootPipeline(new IBootStep[] { new Step(() => order.Add(1)), new Step(() => order.Add(2)) }).RunAsync().GetAwaiter().GetResult();
            CollectionAssert.AreEqual(new[] { 1, 2 }, order);
            var stack = new ShutdownStack();
            order.Clear();
            stack.Own(() => order.Add(1));
            stack.OwnAsync(_ => { order.Add(2); return Task.CompletedTask; });
            stack.ShutdownAsync().GetAwaiter().GetResult();
            CollectionAssert.AreEqual(new[] { 2, 1 }, order);
            Assert.Throws<ObjectDisposedException>(() => stack.ForceDispose());
        }

        [Test]
        public void SharedLoadCoordinatorDeduplicatesConcurrentRequests()
        {
            int loads = 0;
            var gate = new TaskCompletionSource<object>();
            int releases = 0;
            using (var coordinator = new SharedLoadCoordinator<string, object>((_, __) => { loads++; return gate.Task; }, (_, __) => releases++))
            {
                var first = coordinator.AcquireAsync("same");
                var second = coordinator.AcquireAsync("same");
                gate.SetResult(new object());
                var firstLease = first.AsTask().GetAwaiter().GetResult();
                var secondLease = second.AsTask().GetAwaiter().GetResult();
                Assert.That(firstLease.Asset, Is.SameAs(secondLease.Asset));
                Assert.That(loads, Is.EqualTo(1));
                firstLease.Dispose();
                Assert.That(releases, Is.Zero);
                secondLease.Dispose();
                Assert.That(releases, Is.EqualTo(1));
            }
        }

        [Test]
        public void SharedLoadCancellationDoesNotCancelAnotherWaiter()
        {
            var gate = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancel = new CancellationTokenSource();
            using var coordinator = new SharedLoadCoordinator<string, object>((_, token) =>
            {
                token.Register(() => gate.TrySetCanceled());
                return gate.Task;
            }, (_, __) => { });
            var first = coordinator.AcquireAsync("asset", cancel.Token).AsTask();
            var second = coordinator.AcquireAsync("asset");
            cancel.Cancel();
            try { first.GetAwaiter().GetResult(); Assert.Fail("The first request should be canceled."); }
            catch (OperationCanceledException) { }
            Assert.That(gate.Task.IsCompleted, Is.False);
            gate.SetResult(new object());
            using var lease = second.AsTask().GetAwaiter().GetResult();
            coordinator.Dispose();
            Assert.Throws<ObjectDisposedException>(() => coordinator.AcquireAsync("asset"));
        }

        [Test]
        public void PresentationRunsByPhaseAndClosedHostThrows()
        {
            var order = new List<int>();
            var host = new PresentationHost(new EventBus(), ownsEventBus: true);
            host.Add(new Component(PresentationPhases.WorldFx, () => order.Add(20)));
            host.Add(new Component(15, () => order.Add(15)));
            host.Add(new Component(PresentationPhases.PreSync, () => order.Add(0)));
            host.Tick(0.1f);
            CollectionAssert.AreEqual(new[] { 0, 15, 20 }, order);
            host.Dispose();
            Assert.Throws<ObjectDisposedException>(() => host.Tick(0.1f));
        }

        [Test]
        public void PresentationRollsBackAfterFailure()
        {
            using var events = new EventBus();
            using var host = new PresentationHost(events);
            var broken = new BrokenComponent();
            Assert.Throws<InvalidOperationException>(() => host.Add(broken));
            events.Publish(new TestCommand());
            Assert.That(host.Count, Is.Zero);
            Assert.That(broken.Received, Is.Zero);
            Assert.That(broken.Disposed, Is.True);
        }

        [Test]
        public void CommandBusDispatchesAndRejectsUseAfterDispose()
        {
            var bus = new CommandBus();
            bus.Register(new Handler());
            Assert.That(bus.Send(new TestCommand()).Ok, Is.True);
            using var asyncRegistration = bus.RegisterAsync(new AsyncHandler());
            Assert.That(bus.SendAsync(new AsyncCommand()).GetAwaiter().GetResult().Ok, Is.True);
            bus.Dispose();
            Assert.Throws<ObjectDisposedException>(() => bus.Send(new TestCommand()));
        }

        [Test]
        public void ErrorRecoveryRetriesMarkedTransientFailures()
        {
            int calls = 0;
            var policy = new RecoveryPolicy(2, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(1));
            var service = new ErrorRecoveryService(policy: policy,
                delay: (_, __) => Task.CompletedTask);
            var failure = new LiteFramework.Core.Errors.LiteException(
                new LiteFramework.Core.Errors.ErrorCode("test.transient"),
                "temporary", kind: LiteFramework.Core.Errors.ErrorKind.Transient);
            RecoveryOutcome result = service.HandleAsync(failure, "load", _ => Task.FromResult(++calls == 2))
                .GetAwaiter().GetResult();
            Assert.That(result.Result, Is.EqualTo(RecoveryResult.Recovered));
            Assert.That(result.Attempts, Is.EqualTo(2));
        }

        [Test]
        public void LocalVfsWritesAndSettingsNotifyChangedAsynchronously()
        {
            string root = Path.Combine(Path.GetTempPath(), "LiteFrameworkRuntimeTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using (var files = new LocalVirtualFileSystem(new PathProvider(root)))
                {
                    files.WriteTextAsync("nested/value.txt", "hello").GetAwaiter().GetResult();
                    Assert.That(files.ReadTextAsync("nested/value.txt").AsTask().GetAwaiter().GetResult(), Is.EqualTo("hello"));
                    var serializer = new MemorySerializer();
                    using (var settings = new SettingService(files, serializer, filePath: "profile/settings.json"))
                    {
                        ISetting<int> volume = settings.Get("volume", 5);
                        Assert.That(volume.Key, Is.EqualTo("volume"));
                        Assert.That(settings.IsDirty, Is.False);
                        int observed = 0;
                        volume.Changed += value => observed = value;
                        volume.Value = 8;
                        Assert.That(observed, Is.EqualTo(8));
                        Assert.That(settings.IsDirty, Is.True);
                        Directory.CreateDirectory(Path.Combine(root, "profile", "settings.json"));
                        settings.SaveIfDirtyAsync().GetAwaiter().GetResult();
                        Assert.That(settings.IsDirty, Is.True);
                        Directory.Delete(Path.Combine(root, "profile", "settings.json"));
                        settings.SaveIfDirty();
                        Assert.That(settings.IsDirty, Is.False);
                        volume.Value = 9;
                        settings.LoadAsync().GetAwaiter().GetResult();
                        Assert.That(volume.Value, Is.EqualTo(8));
                        Assert.That(observed, Is.EqualTo(8));
                        settings.Dispose();
                        Assert.Throws<ObjectDisposedException>(() => _ = volume.Value);
                    }
                    var missing = files.TryReadJsonAsync<int>(serializer, "missing/value.json").AsTask().GetAwaiter().GetResult();
                    Assert.That(missing.Found, Is.False);
                    files.Dispose();
                    Assert.Throws<ObjectDisposedException>(() => files.ReadBytes("nested/value.txt"));
                }
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }

        private sealed class Step : IBootStep
        {
            private readonly Action _run;
            public Step(Action run) { _run = run; }
            public string Name => "test";
            public float Weight => 1;
            public Task ExecuteAsync(CancellationToken ct) { _run(); return Task.CompletedTask; }
        }
        private sealed class Component : PresentationComponentBase
        {
            private readonly Action _run;
            public Component(int phase, Action run) : base(phase) { _run = run; }
            protected override void OnTick(float deltaTime) => _run();
        }
        private sealed class BrokenComponent : PresentationComponentBase
        {
            public int Received { get; private set; }
            public bool Disposed { get; private set; }
            protected override void OnAttach()
            {
                Subscribe<TestCommand>(_ => Received++);
                throw new InvalidOperationException("attach failed");
            }
            protected override void OnDispose() => Disposed = true;
        }
        private sealed class TestCommand : ICommand { }
        private sealed class Handler : ICommandHandler<TestCommand>
        {
            public CommandResult Execute(TestCommand command) => CommandResult.Success();
        }
        private sealed class AsyncCommand : ICommand { }
        private sealed class AsyncHandler : IAsyncCommandHandler<AsyncCommand>
        {
            public ValueTask<CommandResult> ExecuteAsync(AsyncCommand command, CancellationToken ct) =>
                new ValueTask<CommandResult>(CommandResult.Success());
        }
        private sealed class PathProvider : IPathProvider
        {
            public PathProvider(string rootPath) { RootPath = rootPath; }
            public string RootPath { get; }
        }
        private sealed class MemorySerializer : ITextSerializer
        {
            private readonly Dictionary<string, object> _values = new Dictionary<string, object>();
            private int _next;
            public string Serialize<T>(T value)
            {
                string key = "value-" + _next++;
                _values[key] = value is Dictionary<string, string> values ? new Dictionary<string, string>(values) : (object)value;
                return key;
            }
            public T Deserialize<T>(string text) => (T)_values[text];
        }
    }
}
