using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LiteFramework.Core.Buffers;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Event;
using LiteFramework.Core.Fsm;
using LiteFramework.Core.Logging;
using LiteFramework.Core.Pool;
using LiteFramework.Core.Threading;
using NUnit.Framework;

namespace LiteFramework.Core.Tests
{
    /// <summary>
    /// 验证时钟、状态机、对象池与日志等核心组件。
    /// </summary>
    public sealed class CorePrimitiveTests
    {
        [Test]
        public void GameClockClampsAndPausesWithoutLosingUnscaledTime()
        {
            var clock = new GameClock { MaxDelta = 0.125f, TimeScale = 2f };
            clock.Tick(1f);
            Assert.That(clock.TotalSeconds, Is.EqualTo(0.25d));
            Assert.That(clock.DeltaSeconds, Is.EqualTo(0.25f));
            clock.Paused = true;
            clock.Tick(1f);
            Assert.That(clock.DeltaSeconds, Is.Zero);
            Assert.That(clock.UnscaledDeltaSeconds, Is.EqualTo(0.125f));
            Assert.That(clock.TotalSeconds, Is.EqualTo(0.25d));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(-1f)]
        public void ClockRejectsInvalidArguments(float delta)
        {
            var clock = new GameClock();
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Tick(delta));
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.MaxDelta = delta);
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.TimeScale = delta);
            Assert.Throws<ArgumentOutOfRangeException>(() => new FixedStepClock().Advance(delta));
            Assert.That(clock.TotalSeconds, Is.Zero);
        }

        [Test]
        public void TimeProvidersExposeClockAndDuration()
        {
            var fake = new FakeTimeProvider();
            long start = fake.GetTimestamp();
            fake.Advance(TimeSpan.FromMilliseconds(1234));
            Assert.That(fake.UnixTimeMilliseconds, Is.EqualTo(1234));
            Assert.That(fake.UtcNow, Is.EqualTo(DateTimeOffset.FromUnixTimeMilliseconds(1234)));
            Assert.That(fake.GetElapsedTime(start), Is.EqualTo(TimeSpan.FromMilliseconds(1234)));
            Assert.Throws<ArgumentOutOfRangeException>(() => fake.Advance(TimeSpan.FromTicks(-1)));
            var system = new SystemTimeProvider();
            long timestamp = system.GetTimestamp();
            Assert.That(system.GetElapsedTime(timestamp).Ticks, Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void FixedStepsKeepFractionAndDropExcessWholeSteps()
        {
            var clock = new FixedStepClock(0.125f, 1f, 2);
            Assert.That(clock.Advance(0.0625f), Is.Zero);
            Assert.That(clock.Alpha, Is.EqualTo(0.5f));
            var observed = new List<float>();
            Assert.That(clock.Advance(1f, observed.Add), Is.EqualTo(2));
            Assert.That(observed, Is.EqualTo(new[] { 0.125f, 0.125f }));
            Assert.That(clock.Advance(0.0625f), Is.EqualTo(1));
            Assert.That(clock.TotalSteps, Is.EqualTo(3));
            Assert.That(clock.Alpha, Is.Zero);
        }

        [Test]
        public void RingBufferCopiesWrappedItemsInOrder()
        {
            var ring = new RingBuffer<string>(2);
            ring.Push("a");
            ring.Push("b");
            ring.Push("c");
            var copy = new string[3];
            ring.CopyTo(copy);
            Assert.That(copy, Is.EqualTo(new[] { "b", "c", null }));
            Assert.Throws<ArgumentException>(() => ring.CopyTo(new string[1]));
            ring.Clear();
            Assert.That(ring.IsEmpty, Is.True);
            ring.Push("d");
            Assert.That(ring.Oldest(), Is.EqualTo("d"));
        }

        [Test]
        public void ErrorCodesHaveOrdinalValueSemanticsAndAppearInExceptions()
        {
            var code = new ErrorCode("storage.missing");
            Assert.That(code, Is.EqualTo(new ErrorCode("storage.missing")));
            Assert.That(code, Is.Not.EqualTo(new ErrorCode("Storage.missing")));
            var error = new LiteException(code, "Missing data", kind: ErrorKind.NotFound);
            Assert.That(error.ToString(), Does.Contain("[storage.missing]"));
            Assert.That(error.Kind, Is.EqualTo(ErrorKind.NotFound));
        }

        [Test]
        public void LoggersCacheByCategoryAndSendEnabledEntriesToEverySink()
        {
            var history = new RingBufferLogSink(2);
            int sinkErrors = 0;
            var time = new FakeTimeProvider();
            var factory = new LoggerFactory(new ILogSink[] { new FailingSink(), history }, LogLevel.Debug,
                time, _ => sinkErrors++);
            ILogger logger = factory.CreateLogger("world");
            Assert.That(factory.CreateLogger("world"), Is.SameAs(logger));
            Assert.That(factory.CreateLogger("World"), Is.Not.SameAs(logger));
            logger.Write(LogLevel.Trace, "filtered");
            logger.Write(LogLevel.Debug, "oldest");
            time.Advance(TimeSpan.FromSeconds(1));
            logger.Write(LogLevel.Warning, "warning");
            var problem = new InvalidOperationException();
            logger.Write(LogLevel.Fatal, "fatal", problem);
            var records = history.Snapshot();
            Assert.That(sinkErrors, Is.EqualTo(3));
            Assert.That(records.Length, Is.EqualTo(2));
            Assert.That(records[0].Message, Is.EqualTo("warning"));
            Assert.That(records[1].Exception, Is.SameAs(problem));
            Assert.That(records[1].Timestamp, Is.EqualTo(time.UtcNow));
            Assert.That(records[1].Category, Is.EqualTo("world"));
        }

        [Test]
        public void EventReentrancyObservesCurrentSubscriptionsAndIsolatesFailures()
        {
            var calls = new List<string>();
            using var bus = new EventBus(error => calls.Add(error.Message));
            IDisposable removed = null;
            IDisposable added = null;
            using var first = bus.Subscribe<int>((in int value) =>
            {
                calls.Add($"first:{value}");
                if (value != 1) return;
                removed.Dispose();
                added = bus.Subscribe<int>((in int item) => calls.Add($"added:{item}"));
                bus.Publish(2);
                throw new InvalidOperationException("listener failed");
            });
            using (removed = bus.Subscribe<int>((in int item) => calls.Add("removed")))
            using (bus.Subscribe<int>((in int item) => calls.Add($"last:{item}")))
            {
                bus.Publish(1);
            }
            added.Dispose();
            using var reference = bus.Subscribe<string>((in string item) => calls.Add(item));
            bus.Publish("reference");
            Assert.That(calls, Is.EqualTo(new[] { "first:1", "first:2", "last:2", "added:2",
                "listener failed", "last:1", "reference" }));
        }

        [Test]
        public void UnsubscribeOnWorkerThreadFailsAndLeavesListenerRegistered()
        {
            using var bus = new EventBus();
            int calls = 0;
            using var subscription = bus.Subscribe<int>((in int _) => calls++);
            var error = Task.Run(() =>
            {
                try { subscription.Dispose(); return null; }
                catch (Exception failure) { return failure; }
            }).GetAwaiter().GetResult();
            Assert.That(error, Is.TypeOf<InvalidOperationException>());
            bus.Publish(0);
            Assert.That(calls, Is.EqualTo(1));
            subscription.Dispose();
            bus.Publish(0);
            bus.Dispose();
            Assert.Throws<ObjectDisposedException>(() => bus.Publish(0));
        }

        [Test]
        public void DispatcherPostsStateFromWorkerAndRecoversAfterCallbackThrows()
        {
            int sum = 0;
            var errors = new List<Exception>();
            using var dispatcher = new MainThreadDispatcher(2, errors.Add);
            Assert.That(dispatcher.IsMainThread, Is.True);
            Assert.That(Task.Run(() =>
            {
                dispatcher.Post<int>(value => sum += value, 3);
                dispatcher.Post(() => throw new InvalidOperationException());
                dispatcher.Post<int>(value => sum += value, 5);
                return dispatcher.IsMainThread;
            }).GetAwaiter().GetResult(), Is.False);
            dispatcher.Tick(0f);
            Assert.That(sum, Is.EqualTo(3));
            Assert.That(errors.Count, Is.EqualTo(1));
            dispatcher.Tick(0f);
            Assert.That(sum, Is.EqualTo(8));
            dispatcher.Dispose();
            dispatcher.Dispose();
            Assert.Throws<ObjectDisposedException>(() => dispatcher.Post(() => { }));
            Assert.Throws<ObjectDisposedException>(() => dispatcher.Tick(0f));
        }

        [Test]
        public void PoolPrewarmsReusesInLifoOrderAndDisposesRentalCopiesOnce()
        {
            int created = 0;
            int destroyed = 0;
            using var pool = new ObjectPool<object>(() => { created++; return new object(); },
                onDestroy: _ => destroyed++, maxIdle: 2, diagnoseDoubleRelease: true);
            pool.Prewarm(5);
            Assert.That(created, Is.EqualTo(2));
            object first = pool.Acquire();
            object second = pool.Acquire();
            pool.Release(first);
            pool.Release(second);
            var rental = pool.Rent();
            Assert.That(rental.Value, Is.SameAs(second));
            var copy = rental;
            rental.Dispose();
            copy.Dispose();
            Assert.That(pool.UnusedCount, Is.EqualTo(2));
            pool.Dispose();
            pool.Dispose();
            Assert.That(destroyed, Is.EqualTo(2));
            Assert.Throws<ObjectDisposedException>(() => pool.Acquire());
        }

        [Test]
        public void PoolRejectsNullFactoryResult()
        {
            using var pool = new ObjectPool<object>(() => null);
            Assert.Throws<InvalidOperationException>(() => pool.Acquire());
            Assert.Throws<InvalidOperationException>(() => pool.Prewarm(1));
            Assert.That(pool.UnusedCount, Is.Zero);
        }

        [Test]
        public void BothStateMachinesRequireStartAndAcceptSimulationTicks()
        {
            var calls = new List<string>();
            var flat = new StateMachine<List<string>>(calls);
            flat.RegisterState(new State(1));
            Assert.Throws<InvalidOperationException>(() => _ = flat.CurrentStateId);
            Assert.Throws<InvalidOperationException>(() => flat.Tick(1));
            flat.Start(new StateId(1));
            ((ISimulationTickable)flat).Tick(1);

            var tree = new HierarchicalStateMachine<List<string>>(calls);
            tree.RegisterState(new State(2), defaultChildId: new StateId(3));
            tree.RegisterState(new State(3), parentId: new StateId(2));
            tree.RegisterState(new State(4), parentId: new StateId(2));
            Assert.Throws<InvalidOperationException>(() => _ = tree.CurrentLeafId);
            Assert.Throws<InvalidOperationException>(() => tree.Tick(1));
            tree.Start(new StateId(2));
            Assert.That(tree.CurrentLeafId, Is.EqualTo(new StateId(3)));
            ((ISimulationTickable)tree).Tick(1);
            Assert.That(tree.DispatchEvent(7), Is.True);
            tree.RequestTransition(new StateId(4));
            Assert.That(calls, Is.EqualTo(new[] { "enter:1", "tick:1", "enter:2", "enter:3", "tick:2",
                "tick:3", "event:3", "event:2", "exit:3", "enter:4" }));
        }

        [Test]
        public void HierarchyRejectsCyclesExcessDepthAndUnrelatedDefaultChildren()
        {
            var calls = new List<string>();
            var cycle = new HierarchicalStateMachine<List<string>>(calls);
            cycle.RegisterState(new State(1), parentId: new StateId(2));
            cycle.RegisterState(new State(2), parentId: new StateId(1));
            Assert.That(Assert.Throws<InvalidOperationException>(() => cycle.Start(new StateId(1))).Message,
                Does.Contain("cycle"));

            var deep = new HierarchicalStateMachine<List<string>>(calls, maxDepth: 1);
            deep.RegisterState(new State(1));
            deep.RegisterState(new State(2), parentId: new StateId(1));
            Assert.Throws<InvalidOperationException>(() => deep.Start(new StateId(2)));

            var unrelated = new HierarchicalStateMachine<List<string>>(calls);
            unrelated.RegisterState(new State(1), defaultChildId: new StateId(2));
            unrelated.RegisterState(new State(2));
            Assert.Throws<InvalidOperationException>(() => unrelated.Start(new StateId(1)));
            Assert.That(calls, Is.Empty);
        }

        /// <summary>
        /// 模拟写入时抛出异常的日志接收器。
        /// </summary>
        private sealed class FailingSink : ILogSink
        {
            public void Write(in LogEntry entry) => throw new InvalidOperationException();
        }

        /// <summary>
        /// 记录状态回调并处理整数事件，供状态机测试断言。
        /// </summary>
        private sealed class State : IState<List<string>>, IStateEventHandler<List<string>, int>
        {
            private readonly int _number;
            public State(int number) { _number = number; Id = new StateId(number); }
            public StateId Id { get; }
            public int Priority => 0;
            public bool IsTerminal => false;
            public bool CanEnter(List<string> context) => true;
            public bool CanExit(List<string> context) => true;
            public void OnEnter(List<string> context) => context.Add($"enter:{_number}");
            public void OnTick(List<string> context, float fixedDt) => context.Add($"tick:{_number}");
            public void OnExit(List<string> context) => context.Add($"exit:{_number}");
            public bool OnEvent(List<string> context, in int message)
            {
                context.Add($"event:{_number}");
                return _number == 2;
            }
        }
    }
}
